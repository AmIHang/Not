using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Not.Schema;

namespace Not.Designer;

/// <summary>The update script written, and its changes (table, text, dataLoss); <see cref="File"/> null: none was needed.</summary>
public sealed record WrittenScript(string? File, JsonArray Changes);

/// <summary>
/// The update scripts of an application, as the designer writes them when the model, the modules or the languages change,
/// or the user asks. The project's own web app compares its model with the schema its scripts lead to (so with the framework version
/// of the project): the designer runs it with a command (RunNotSchemaCommand), built into a folder of its own so a running
/// app is not in the way.
/// </summary>
public static class SchemaDesign
{
    private const string Command = "RunNotSchemaCommand";

    /// <summary>The project's web app: a web project next to the project file whose Program.cs runs the command; null if none.</summary>
    public static string? WebProject(string projectFile)
    {
        var root = Path.GetDirectoryName(Path.GetFullPath(projectFile))!;
        return Directory.EnumerateDirectories(root)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.csproj"))
            .FirstOrDefault(p => File.ReadAllText(p).Contains("Microsoft.NET.Sdk.Web", StringComparison.Ordinal)
                && File.Exists(Path.Combine(Path.GetDirectoryName(p)!, "Program.cs"))
                && File.ReadAllText(Path.Combine(Path.GetDirectoryName(p)!, "Program.cs")).Contains(Command, StringComparison.Ordinal));
    }

    /// <summary>One run at a time: they share a folder, and each script starts from the schema the one before leads to.</summary>
    private static readonly SemaphoreSlim Turn = new(1, 1);

    /// <summary>The script written last for each project, and how many were before it.</summary>
    private static readonly ConcurrentDictionary<string, (int Count, WrittenScript Script)> Last = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Writes the next script if the model has changes no script covers yet, named after them. A project without a web
    /// app that runs the command (e.g. a module) has no scripts to write; a problem only if the user <paramref name="asked"/>.
    /// Several pages may show the project and ask at once: one writes the script, and all are told of it.
    /// </summary>
    public static async Task<WrittenScript> UpdateAsync(string projectFile, bool asked = false, CancellationToken cancel = default)
    {
        if (!asked && WebProject(projectFile) == null)
            return new(null, []);
        var known = Last.GetValueOrDefault(projectFile).Count;
        await Turn.WaitAsync(cancel);
        try
        {
            // References changed in the project file: the build would write them anew, fail and ask to build again.
            PackageReferences.Update(NotProjectLoader.Parse(await File.ReadAllTextAsync(projectFile, cancel)), Path.ChangeExtension(projectFile, ".packages.props"));
            var pending = await RunAsync(projectFile, ["pending"], build: true, cancel);
            var changes = pending["changes"]!.AsArray();
            if (changes.Count == 0)
                return Last.TryGetValue(projectFile, out var last) && last.Count > known ? last.Script : new(null, []);
            var name = pending["scripts"]!.AsArray().Count == 0 ? "Init" : ScriptName(changes.Select(c => (string)c!["table"]!));
            // The app as it was just built, so the script has the changes compared.
            var written = await RunAsync(projectFile, ["script", name], build: false, cancel);
            var script = new WrittenScript((string)written["file"]!, changes);
            Last[projectFile] = (Last.GetValueOrDefault(projectFile).Count + 1, script);
            return script;
        }
        finally
        {
            Turn.Release();
        }
    }

    /// <summary>A script's name from the tables it changes, e.g. Customer_Order; of more than three: Model.</summary>
    public static string ScriptName(IEnumerable<string> tables)
    {
        var names = tables.Select(t => string.Concat(t.Where(c => char.IsAsciiLetterOrDigit(c) || c == '_'))).Where(t => t != "").Distinct().ToList();
        return names.Count is > 0 and <= 3 ? string.Join('_', names) : "Model";
    }

    /// <summary>Writes the first script of a new project: its file's name.</summary>
    public static async Task<string> InitAsync(string projectFile, CancellationToken cancel = default)
    {
        await Turn.WaitAsync(cancel);
        try
        {
            return (string)(await RunAsync(projectFile, ["script", "Init"], build: true, cancel))["file"]!;
        }
        finally
        {
            Turn.Release();
        }
    }

    private static async Task<JsonNode> RunAsync(string projectFile, string[] command, bool build, CancellationToken cancel)
    {
        var web = WebProject(projectFile)
            ?? throw new InvalidOperationException($"No web app found that creates update scripts: its Program.cs must call {Command}.");
        var work = Path.Combine(Path.GetTempPath(), "not-schema", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(projectFile))))[..16]);
        Directory.CreateDirectory(work);
        var result = Path.Combine(work, "result.json");
        File.Delete(result);
        var start = new ProcessStartInfo("dotnet", ["run", .. build ? (string[])[] : ["--no-build"], "--project", web, $"--property:OutputPath={work}{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
            "--", "--not-schema", .. command, result])
        {
            WorkingDirectory = Path.GetDirectoryName(web)!, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet does not start.");
        var output = process.StandardOutput.ReadToEndAsync(cancel);
        var error = process.StandardError.ReadToEndAsync(cancel);
        await process.WaitForExitAsync(cancel);
        if (process.ExitCode != 0 || !File.Exists(result))
        {
            // The build's errors, or the app's exception: the last lines say what went wrong.
            var lines = (await output + await error).Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
            var problems = lines.Where(l => l.Contains(" error ", StringComparison.Ordinal) || l.Contains("Exception", StringComparison.Ordinal)).Distinct().Take(8).ToList();
            throw new InvalidOperationException($"{Path.GetFileNameWithoutExtension(web)} failed:\n"
                + string.Join("\n", problems.Count > 0 ? problems : lines.TakeLast(8)));
        }
        return JsonNode.Parse(await File.ReadAllTextAsync(result, cancel)) ?? throw new InvalidOperationException("The app wrote no result.");
    }
}
