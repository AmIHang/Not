using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Not.Core.EF.Persistence.Model;
using Not.Core.Model.Metadata;
using Not.Core.Persistence;

namespace Not.Core.EF.Persistence.Schema;

/// <summary>
/// The database schema an application's update scripts lead to: its tables and columns, each with its identity in the
/// model (a class's cid, a property's model id), so the next comparison recognises a renamed table or column. Kept as
/// schema.json next to the scripts and moved on by each script the designer creates.
/// </summary>
public sealed record SchemaSnapshot(string Provider, List<SchemaTable> Tables)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json) + "\n";

    public static SchemaSnapshot FromJson(string json)
        => JsonSerializer.Deserialize<SchemaSnapshot>(json, Json) ?? throw new InvalidOperationException("The schema snapshot is empty.");

    /// <summary>The schema of the context's model.</summary>
    public static SchemaSnapshot Of(DbContext context)
    {
        var classes = context is ModelDefinition definition ? definition.ClassInfos.ToDictionary(c => c.Type) : [];
        var tables = context.GetService<IDesignTimeModel>().Model.GetRelationalModel().Tables;
        var ids = tables.ToDictionary(t => t, t => TableId(t, classes));
        return new(context.Database.ProviderName ?? "", [.. tables.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t => new SchemaTable(
            ids[t], t.Name,
            [.. t.Columns.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => new SchemaColumn(ColumnId(c, classes), c.Name, c.StoreType, c.IsNullable))],
            [.. t.ForeignKeyConstraints.OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => new SchemaForeignKey(
                f.Name, [.. f.Columns.Select(c => ColumnId(c, classes))], ids[f.PrincipalTable], [.. f.PrincipalColumns.Select(c => ColumnId(c, classes))]))],
            [.. t.Indexes.OrderBy(i => i.Name, StringComparer.Ordinal).Select(i => new SchemaIndex(i.Name, [.. i.Columns.Select(c => ColumnId(c, classes))], i.IsUnique))]))]);
    }

    /// <summary>The cid of the class whose table it is (in hex); the root of the table's classes.</summary>
    private static string TableId(ITable table, Dictionary<Type, ClassInfo> classes)
    {
        var owner = table.EntityTypeMappings.Select(m => m.TypeBase).OfType<IEntityType>()
            .FirstOrDefault(e => e.BaseType == null || e.BaseType.GetTableName() != table.Name);
        return owner != null && classes.TryGetValue(owner.ClrType, out var c) ? c.CID.ToString("X") : $"table:{table.Name}";
    }

    /// <summary>
    /// What a column holds in the model: "OID", "@CID" (the class of a row), "@Version", or the model id of its property (a
    /// reference's for its FK), with ":de" for a language of a localized string.
    /// </summary>
    private static string ColumnId(IColumn column, Dictionary<Type, ClassInfo> classes)
    {
        var p = column.PropertyMappings.First().Property;
        if (p.IsPrimaryKey())
            return "OID";
        if (p.DeclaringType is IEntityType e && e.GetRootType().FindDiscriminatorProperty() == p)
            return "@CID";
        if (p.Name == DatabaseContext.VersionProperty)
            return DatabaseContext.VersionProperty;
        Type owner = p.DeclaringType.ClrType;
        var name = p.Name;
        string? culture = null;
        if (p.IsShadowProperty() && p.GetContainingForeignKeys().FirstOrDefault() is { DependentToPrincipal: { } navigation } fk)
            (owner, name) = (fk.DeclaringEntityType.ClrType, navigation.Name);
        else if (p.IsShadowProperty() && name.IndexOf("__", StringComparison.Ordinal) is > 0 and var at)
            (name, culture) = (name[..at], name[(at + 2)..]);
        var id = classes.GetValueOrDefault(owner)?.GetProperty(name)?.ModelId ?? $"column:{column.Name}";
        return culture == null ? id : $"{id}:{culture}";
    }
}

public sealed record SchemaTable(string Id, string Name, List<SchemaColumn> Columns, List<SchemaForeignKey> ForeignKeys, List<SchemaIndex> Indexes);

/// <summary>Type is the store type, as the database names it (e.g. "character varying(120)", "TEXT").</summary>
public sealed record SchemaColumn(string Id, string Name, string Type, bool Nullable);

/// <summary>Columns are column ids of the table, Principal the id of the table it refers to.</summary>
public sealed record SchemaForeignKey(string Name, List<string> Columns, string Principal, List<string> PrincipalColumns);

public sealed record SchemaIndex(string Name, List<string> Columns, bool Unique);
