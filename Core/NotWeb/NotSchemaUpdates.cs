using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Not.Core.EF.Persistence.Schema;
using Not.Core.Persistence;

namespace Not.Web;

/// <summary>
/// The update scripts of an application at its start: the database runs the scripts it has not run yet (those the build
/// put into the model assembly). And the commands the designer runs the application with to see what a next script would
/// change and to write it: the application then does that and does not start.
/// </summary>
public static class NotSchemaUpdates
{
    /// <summary>
    /// Runs the update scripts the database has not run yet. With <paramref name="projectFile"/> (while developing) it
    /// also warns when the model has changes no script covers yet.
    /// </summary>
    public static WebApplication UpdateNotSchema(this WebApplication app, string? projectFile = null)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        SchemaUpdates.Apply(db, SchemaUpdates.ScriptsOf(db.GetType().Assembly), app.Logger);
        if (projectFile != null && File.Exists(projectFile))
        {
            var pending = SchemaUpdates.Pending(SchemaUpdates.FolderOf(projectFile), db);
            if (!pending.IsEmpty)
                app.Logger.LogWarning("The model has changes no update script covers yet ({Changes}): create a script in the designer (Overview, Database).",
                    string.Join("; ", pending.Changes.Select(c => $"{c.Table}: {c.Text}")));
        }
        return app;
    }

    /// <summary>
    /// The designer's commands; true if the arguments hold one, which then ran:
    /// <c>--not-schema pending &lt;result.json&gt;</c> writes what a next script would change (and its SQL),
    /// <c>--not-schema script &lt;Name&gt; &lt;result.json&gt;</c> writes the script into the SchemaUpdates folder (and the same after it).
    /// </summary>
    public static bool RunNotSchemaCommand(this WebApplication app, string[] args, string projectFile)
    {
        var at = Array.IndexOf(args, "--not-schema");
        if (at < 0)
            return false;
        string Arg(int i) => at + i < args.Length ? args[at + i] : throw new ArgumentException("--not-schema pending <result.json> | script <Name> <result.json>");
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        var folder = SchemaUpdates.FolderOf(projectFile);
        var (result, output) = Arg(1) switch
        {
            "pending" => (Pending(folder, db), Arg(2)),
            "script" => (Pending(folder, db, SchemaUpdates.WriteScript(folder, Arg(2), db)), Arg(3)),
            var other => throw new ArgumentException($"--not-schema {other}: pending or script."),
        };
        File.WriteAllText(output, JsonSerializer.Serialize(result, JsonSerializerOptions.Web));
        return true;
    }

    /// <summary>What a next script would change; after writing one also its file.</summary>
    private static object Pending(string folder, DatabaseContext db, string? written = null)
    {
        var update = SchemaUpdates.Pending(folder, db);
        return new
        {
            File = written,
            Provider = db.Database.ProviderName,
            update.Changes,
            Sql = update.IsEmpty ? "" : SchemaComparer.Sql(update, db),
            Scripts = SchemaUpdates.ScriptsIn(folder).Select(s => s.Name),
        };
    }
}
