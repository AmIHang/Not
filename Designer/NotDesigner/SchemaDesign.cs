using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Not.Designer;

/// <summary>
/// The update scripts of an application, as the designer shows and writes them. The project's own web app compares its
/// model with the schema its scripts lead to (so with the framework version of the project): the designer runs it with
/// a command (RunNotSchemaCommand), built into a folder of its own so a running app is not in the way.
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

    /// <summary>What a next script would change (changes, SQL) and the scripts there are.</summary>
    public static async Task<JsonNode> PendingAsync(string projectFile, CancellationToken cancel = default)
        => await RunAsync(projectFile, ["pending"], cancel);

    /// <summary>Writes the next script: its file, and what a next script would change then.</summary>
    public static Task<JsonNode> WriteAsync(string projectFile, string name, CancellationToken cancel = default)
        => RunAsync(projectFile, ["script", name], cancel);

    private static async Task<JsonNode> RunAsync(string projectFile, string[] command, CancellationToken cancel)
    {
        var web = WebProject(projectFile)
            ?? throw new InvalidOperationException($"No web app next to the project file runs {Command} (in its Program.cs): the designer needs it for the update scripts.");
        var work = Path.Combine(Path.GetTempPath(), "not-schema", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(projectFile))))[..16]);
        Directory.CreateDirectory(work);
        var result = Path.Combine(work, "result.json");
        File.Delete(result);
        var start = new ProcessStartInfo("dotnet", ["run", "--project", web, $"--property:OutputPath={work}{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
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
            throw new InvalidOperationException($"{Path.GetFileName(web)} could not {(command[0] == "script" ? "write the script" : "compare its model")}:\n"
                + string.Join("\n", problems.Count > 0 ? problems : lines.TakeLast(8)));
        }
        return JsonNode.Parse(await File.ReadAllTextAsync(result, cancel)) ?? throw new InvalidOperationException("The app wrote no result.");
    }
}
