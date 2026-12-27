using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Not.Core.EF.Persistence.Schema;

/// <summary>A change an update script makes, in words; DataLoss: it may lose data (a dropped column, a narrower type).</summary>
public sealed record SchemaChange(string Table, string Text, bool DataLoss = false);

/// <summary>What brings a database from one schema to the model's: the operations, the changes in words, and the schema after.</summary>
public sealed record SchemaUpdate(SchemaSnapshot After, IReadOnlyList<SchemaChange> Changes, IReadOnlyList<MigrationOperation> Operations)
{
    public bool IsEmpty => Operations.Count == 0;
}

/// <summary>
/// Compares the schema a database has (its snapshot) with the model's, matching tables and columns by their identity in
/// the model: a renamed property renames its column and keeps its data. The SQL is the database provider's own (EF's),
/// SQLite's table rebuilds included.
/// </summary>
public static partial class SchemaComparer
{
    /// <summary>The update from <paramref name="before"/> (null: an empty database) to the context's model.</summary>
    public static SchemaUpdate Compare(SchemaSnapshot? before, DbContext context)
    {
        var after = SchemaSnapshot.Of(context);
        if (before != null && before.Provider != after.Provider)
            throw new InvalidOperationException($"The schema snapshot is for {before.Provider}, the application uses {after.Provider}.");
        // What creating the database from scratch takes: the definitions of new tables, columns, keys and indexes.
        var full = context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.GetService<IDesignTimeModel>().Model.GetRelationalModel());
        var creates = full.OfType<CreateTableOperation>().ToDictionary(c => c.Name);
        var indexes = full.OfType<CreateIndexOperation>().ToList();
        if (before == null)
            return new(after, [.. after.Tables.Select(t => new SchemaChange(t.Name, "new table"))], full);

        var (dropKeys, dropIndexes, renames, dropColumns, dropTables, addColumns, alters, createIndexes, addKeys) =
            (new List<MigrationOperation>(), new List<MigrationOperation>(), new List<MigrationOperation>(), new List<MigrationOperation>(),
             new List<MigrationOperation>(), new List<MigrationOperation>(), new List<MigrationOperation>(), new List<MigrationOperation>(), new List<MigrationOperation>());
        var changes = new List<SchemaChange>();
        var oldTables = ById(before.Tables, t => t.Id);
        var newTables = ById(after.Tables, t => t.Id);
        var mapping = context.GetService<IRelationalTypeMappingSource>();
        var sql = context.GetService<ISqlGenerationHelper>();

        foreach (var o in before.Tables)
        {
            if (!newTables.TryGetValue(o.Id, out var n))
            {
                dropTables.Add(new DropTableOperation { Name = o.Name });
                changes.Add(new(o.Name, "table dropped", true));
                continue;
            }
            var create = creates[n.Name];
            if (o.Name != n.Name)
            {
                renames.Insert(0, new RenameTableOperation { Name = o.Name, NewName = n.Name });
                changes.Add(new(n.Name, $"renamed from {o.Name}"));
            }

            var oldColumns = ById(o.Columns, c => c.Id);
            var newColumns = ById(n.Columns, c => c.Id);
            foreach (var oc in o.Columns)
            {
                if (!newColumns.TryGetValue(oc.Id, out var nc))
                {
                    dropColumns.Add(new DropColumnOperation { Table = n.Name, Name = oc.Name });
                    changes.Add(new(n.Name, $"column {oc.Name} dropped", true));
                    continue;
                }
                if (oc.Name != nc.Name)
                {
                    renames.Add(new RenameColumnOperation { Table = n.Name, Name = oc.Name, NewName = nc.Name });
                    changes.Add(new(n.Name, $"column {nc.Name} renamed from {oc.Name}"));
                }
                if (oc.Type == nc.Type && oc.Nullable == nc.Nullable)
                    continue;
                var definition = create.Columns.First(c => c.Name == nc.Name);
                var alter = Copy(new AlterColumnOperation(), definition, n.Name);
                alter.OldColumn = new AddColumnOperation { Name = nc.Name, Table = n.Name, ClrType = definition.ClrType, ColumnType = oc.Type, IsNullable = oc.Nullable };
                if (oc.Nullable && !nc.Nullable)
                {
                    // A column that becomes required gets its type's default where it has none.
                    var literal = mapping.FindMapping(definition.ClrType)!.GenerateSqlLiteral(DefaultOf(definition.ClrType));
                    alters.Add(new SqlOperation { Sql = $"UPDATE {sql.DelimitIdentifier(n.Name)} SET {sql.DelimitIdentifier(nc.Name)} = {literal} WHERE {sql.DelimitIdentifier(nc.Name)} IS NULL;" });
                }
                alters.Add(alter);
                var loss = oc.Type != nc.Type && !Widens(oc.Type, nc.Type);
                changes.Add(new(n.Name, oc.Type != nc.Type
                    ? $"column {nc.Name}: {oc.Type} → {nc.Type}{(oc.Nullable == nc.Nullable ? "" : nc.Nullable ? ", optional" : ", required")}"
                    : $"column {nc.Name} {(nc.Nullable ? "optional" : "required (empty values get the default)")}", loss));
            }
            foreach (var nc in n.Columns.Where(c => !oldColumns.ContainsKey(c.Id)))
            {
                var add = Copy(new AddColumnOperation(), create.Columns.First(c => c.Name == nc.Name), n.Name);
                // Rows there are get the type's default for a required column.
                if (!add.IsNullable && add.DefaultValue == null && add.DefaultValueSql == null && add.ComputedColumnSql == null)
                    add.DefaultValue = DefaultOf(add.ClrType);
                addColumns.Add(add);
                changes.Add(new(n.Name, $"column {nc.Name} added"));
            }

            var oldKeys = o.ForeignKeys.ToDictionary(KeyOf);
            var newKeys = n.ForeignKeys.ToDictionary(KeyOf);
            foreach (var (key, fk) in oldKeys.Where(k => !newKeys.TryGetValue(k.Key, out var same) || same.Name != k.Value.Name))
                dropKeys.Add(new DropForeignKeyOperation { Table = o.Name, Name = fk.Name });
            foreach (var (key, fk) in newKeys.Where(k => !oldKeys.TryGetValue(k.Key, out var same) || same.Name != k.Value.Name))
            {
                addKeys.Add(create.ForeignKeys.First(f => f.Name == fk.Name));
                if (!oldKeys.ContainsKey(key))
                    changes.Add(new(n.Name, $"foreign key {fk.Name} added"));
            }

            var oldIndexes = o.Indexes.ToDictionary(IndexKey);
            var newIndexes = n.Indexes.ToDictionary(IndexKey);
            foreach (var (key, index) in oldIndexes)
            {
                if (!newIndexes.TryGetValue(key, out var same))
                    dropIndexes.Add(new DropIndexOperation { Table = o.Name, Name = index.Name });
                else if (same.Name != index.Name)
                    renames.Add(new RenameIndexOperation { Table = n.Name, Name = index.Name, NewName = same.Name });
            }
            foreach (var (key, index) in newIndexes.Where(i => !oldIndexes.ContainsKey(i.Key)))
            {
                createIndexes.Add(indexes.First(i => i.Table == n.Name && i.Name == index.Name));
                changes.Add(new(n.Name, $"{(index.Unique ? "unique " : "")}index {index.Name} added"));
            }
        }

        // New tables in the order EF creates them (a table before those that refer to it), with their indexes.
        var newOnes = after.Tables.Where(t => !oldTables.ContainsKey(t.Id)).Select(t => t.Name).ToHashSet();
        var createTables = full.Where(o => o is CreateTableOperation c && newOnes.Contains(c.Name) || o is CreateIndexOperation i && newOnes.Contains(i.Table)).ToList();
        changes.AddRange(newOnes.Order(StringComparer.Ordinal).Select(t => new SchemaChange(t, "new table")));

        return new(after, changes, [.. dropKeys, .. dropIndexes, .. renames, .. dropColumns, .. dropTables, .. createTables, .. addColumns, .. alters, .. createIndexes, .. addKeys]);
    }

    /// <summary>The update as SQL of the context's database, one statement after the other.</summary>
    public static string Sql(SchemaUpdate update, DbContext context)
    {
        // SQLite rebuilds a table for what it cannot alter; it takes the table's columns from the model.
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(update.Operations, context.GetService<IDesignTimeModel>().Model);
        var text = new StringBuilder();
        foreach (var command in commands)
            text.Append(command.CommandText.TrimEnd()).Append('\n');
        return text.ToString();
    }

    private static Dictionary<string, T> ById<T>(IEnumerable<T> items, Func<T, string> id)
        => items.GroupBy(id).ToDictionary(g => g.Key, g => g.First());

    private static string KeyOf(SchemaForeignKey fk) => $"{string.Join(",", fk.Columns)}->{fk.Principal}({string.Join(",", fk.PrincipalColumns)})";

    private static string IndexKey(SchemaIndex index) => $"{string.Join(",", index.Columns)}{(index.Unique ? "!" : "")}";

    /// <summary>A copy of a column of a new table's definition, for the table as it is.</summary>
    private static T Copy<T>(T column, AddColumnOperation definition, string table) where T : ColumnOperation
    {
        column.Table = table;
        column.Schema = definition.Schema;
        column.ClrType = definition.ClrType;
        column.ColumnType = definition.ColumnType;
        column.IsUnicode = definition.IsUnicode;
        column.IsFixedLength = definition.IsFixedLength;
        column.MaxLength = definition.MaxLength;
        column.Precision = definition.Precision;
        column.Scale = definition.Scale;
        column.IsRowVersion = definition.IsRowVersion;
        column.IsNullable = definition.IsNullable;
        column.DefaultValue = definition.DefaultValue;
        column.DefaultValueSql = definition.DefaultValueSql;
        column.ComputedColumnSql = definition.ComputedColumnSql;
        column.IsStored = definition.IsStored;
        column.Comment = definition.Comment;
        column.Collation = definition.Collation;
        column.AddAnnotations(definition.GetAnnotations());
        switch (column)
        {
            case AddColumnOperation add: add.Name = definition.Name; break;
            case AlterColumnOperation alter: alter.Name = definition.Name; break;
        }
        return column;
    }

    private static object DefaultOf(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type == typeof(string) ? "" : Activator.CreateInstance(type)!;
    }

    /// <summary>Whether a column of type <paramref name="from"/> fits into <paramref name="to"/>: the same type, as long or longer.</summary>
    private static bool Widens(string from, string to)
    {
        var (a, b) = (Sized().Match(from), Sized().Match(to));
        return a.Success && b.Success && a.Groups[1].Value == b.Groups[1].Value && int.Parse(b.Groups[2].Value) >= int.Parse(a.Groups[2].Value);
    }

    [GeneratedRegex(@"^(.+)\((\d+)\)$")]
    private static partial Regex Sized();
}
