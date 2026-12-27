using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Not.Core.EF.Persistence.Schema;

/// <summary>An update script: its file name (which orders the scripts) and its SQL.</summary>
public sealed record SchemaScript(string Name, string Sql);

/// <summary>
/// The update scripts of an application, which bring its database to the schema of its model: SQL files in the folder
/// SchemaUpdates next to its project file, run in the order of their names, each once. The build puts them into the
/// model assembly; schema.json in the folder is the schema they lead to, which the next script starts from.
/// </summary>
public static partial class SchemaUpdates
{
    /// <summary>The table that lists the scripts a database has run.</summary>
    public const string VersionTable = "__NotSchemaVersion";
    public const string FolderName = "SchemaUpdates";
    public const string SnapshotFile = "schema.json";
    /// <summary>The prefix of the scripts' names as resources of the model assembly.</summary>
    public const string ResourcePrefix = "Not.SchemaUpdates.";

    /// <summary>The scripts the build put into the assembly of the context's model.</summary>
    public static IReadOnlyList<SchemaScript> ScriptsOf(Assembly assembly)
        => [.. assembly.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.Ordinal))
            .Select(n =>
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(n)!);
                return new SchemaScript(n[ResourcePrefix.Length..], reader.ReadToEnd());
            })
            .OrderBy(s => s.Name, StringComparer.Ordinal)];

    /// <summary>The scripts in a folder, in the order they run.</summary>
    public static IReadOnlyList<SchemaScript> ScriptsIn(string folder)
        => !Directory.Exists(folder) ? []
            : [.. Directory.EnumerateFiles(folder, "*.sql").Select(f => new SchemaScript(Path.GetFileName(f), File.ReadAllText(f))).OrderBy(s => s.Name, StringComparer.Ordinal)];

    /// <summary>
    /// Runs the scripts the database has not run yet, in one transaction, and returns their names. A database with
    /// tables but no record of scripts (made before there were any) is refused: its schema is unknown.
    /// </summary>
    public static IReadOnlyList<string> Apply(DbContext context, IEnumerable<SchemaScript> scripts, ILogger? log = null)
    {
        var database = context.Database;
        var sqlite = database.ProviderName?.Contains("Sqlite", StringComparison.Ordinal) == true;
        var connection = database.GetDbConnection();
        database.OpenConnection();
        try
        {
            // SQLite rebuilds tables for some changes; with foreign keys on, dropping the old one would delete what refers to it.
            if (sqlite)
                Execute(connection, null, "PRAGMA foreign_keys = 0;");
            using var transaction = connection.BeginTransaction();
            // Several instances may start at once: one runs the scripts, the others wait and find them run.
            if (!sqlite)
                Execute(connection, transaction, "SELECT pg_advisory_xact_lock(7461002);");
            var applied = Applied(connection, transaction);
            var pending = scripts.Where(s => !applied.Contains(s.Name)).OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
            if (applied.Count == 0 && pending.Count > 0 && HasTables(connection, transaction, sqlite))
                throw new InvalidOperationException(
                    $"The database has tables, but no update scripts were run on it ({VersionTable} is empty): it was made before the update scripts. Create it again, or record the scripts its schema matches in {VersionTable}.");
            foreach (var script in pending)
            {
                log?.LogInformation("Running the schema update {Script}.", script.Name);
                try
                {
                    Execute(connection, transaction, script.Sql);
                }
                catch (DbException e)
                {
                    throw new InvalidOperationException($"The schema update {script.Name} failed: {e.Message}", e);
                }
                using var record = connection.CreateCommand();
                record.Transaction = transaction;
                record.CommandText = $"INSERT INTO \"{VersionTable}\" (\"Script\", \"Applied\") VALUES (@script, @applied);";
                Parameter(record, "@script", script.Name);
                Parameter(record, "@applied", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                record.ExecuteNonQuery();
            }
            if (sqlite && pending.Count > 0)
                using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText = "PRAGMA foreign_key_check;";
                    using var reader = check.ExecuteReader();
                    if (reader.Read())
                        throw new InvalidOperationException($"After the schema updates, rows of {reader.GetString(0)} refer to rows that do not exist.");
                }
            transaction.Commit();
            if (pending.Count > 0)
                log?.LogInformation("{Count} schema updates run.", pending.Count);
            return [.. pending.Select(s => s.Name)];
        }
        finally
        {
            if (sqlite)
                Execute(connection, null, "PRAGMA foreign_keys = 1;");
            database.CloseConnection();
        }
    }

    private static HashSet<string> Applied(DbConnection connection, DbTransaction transaction)
    {
        Execute(connection, transaction, $"CREATE TABLE IF NOT EXISTS \"{VersionTable}\" (\"Script\" varchar(256) NOT NULL PRIMARY KEY, \"Applied\" varchar(40) NOT NULL);");
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT \"Script\" FROM \"{VersionTable}\";";
        using var reader = command.ExecuteReader();
        var result = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read())
            result.Add(reader.GetString(0));
        return result;
    }

    private static bool HasTables(DbConnection connection, DbTransaction transaction, bool sqlite)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sqlite
            ? $"SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' AND name <> '{VersionTable}';"
            : $"SELECT count(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name <> '{VersionTable}';";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    private static void Execute(DbConnection connection, DbTransaction? transaction, string sql)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        // An update of a large table may take long.
        command.CommandTimeout = 0;
        command.ExecuteNonQuery();
    }

    private static void Parameter(DbCommand command, string name, object value)
    {
        var p = command.CreateParameter();
        p.ParameterName = name;
        p.DbType = DbType.String;
        p.Value = value;
        command.Parameters.Add(p);
    }

    // ── While developing: the folder of the scripts ──────────────────────────

    /// <summary>The folder of an application's scripts, next to its project file.</summary>
    public static string FolderOf(string projectFile) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(projectFile))!, FolderName);

    /// <summary>The schema the folder's scripts lead to; null before the first script.</summary>
    public static SchemaSnapshot? SnapshotIn(string folder)
        => File.Exists(Path.Combine(folder, SnapshotFile)) ? SchemaSnapshot.FromJson(File.ReadAllText(Path.Combine(folder, SnapshotFile))) : null;

    /// <summary>What a next script in the folder would change: from the schema its scripts lead to, to the model's.</summary>
    public static SchemaUpdate Pending(string folder, DbContext context) => SchemaComparer.Compare(SnapshotIn(folder), context);

    /// <summary>
    /// Writes the next script into the folder (yyyyMMdd_NN_Name.sql) and moves its schema on; with no change of the model
    /// an empty one, for SQL of one's own (moving data, fixing rows). Returns the file's name.
    /// </summary>
    public static string WriteScript(string folder, string name, DbContext context, DateTime? today = null)
    {
        if (!ScriptName().IsMatch(name))
            throw new ArgumentException($"'{name}' is no name for a script: letters, digits and _ only.", nameof(name));
        var update = Pending(folder, context);
        Directory.CreateDirectory(folder);
        var day = (today ?? DateTime.Now).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var number = ScriptsIn(folder).Select(s => s.Name).Where(n => n.StartsWith(day + "_", StringComparison.Ordinal))
            .Select(n => int.TryParse(n.Split('_')[1], out var i) ? i : 0).DefaultIfEmpty(0).Max() + 1;
        var file = $"{day}_{number:00}_{name}.sql";
        var header = $"-- {name}\n" + (update.IsEmpty ? "-- SQL of its own: the model did not change.\n"
            : string.Concat(update.Changes.Select(c => $"-- {c.Table}: {c.Text}{(c.DataLoss ? " (may lose data)" : "")}\n"))) + "\n";
        File.WriteAllText(Path.Combine(folder, file), header + (update.IsEmpty ? "" : SchemaComparer.Sql(update, context)));
        File.WriteAllText(Path.Combine(folder, SnapshotFile), update.After.ToJson());
        return file;
    }

    [GeneratedRegex("^[A-Za-z0-9_]+$")]
    private static partial Regex ScriptName();
}
