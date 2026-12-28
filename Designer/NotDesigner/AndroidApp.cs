using System.Text.RegularExpressions;
using Not.Schema;

namespace Not.Designer;

/// <summary>The Android app to add to the project <see cref="Path"/> (its file or folder), by its id in Android.</summary>
public sealed record AndroidAppChange(string Path, string AppId);

/// <summary>
/// The Android app of an application: its web client packed with Capacitor. Adding it copies the framework's template
/// (Templates/Android) into the web project; where the project has a JSON file of the template already (package.json,
/// appsettings.json), it gets the template's entries. The client's main.tsx loads the app's part. Removing undoes all of it.
/// </summary>
public static partial class AndroidApp
{
    private const string Import = "if (import.meta.env.MODE === 'app') await import('./android');";
    private const string Comment = "// The Android app (npm run app); the web app leaves this out.";
    /// <summary>In package.json, npm keeps these in the order of the alphabet.</summary>
    private static readonly string[] Sorted = ["dependencies", "devDependencies"];

    // Also the scheme of the address a sign-in comes back to: no capitals and no _.
    [GeneratedRegex(@"^[a-z][a-z0-9]*(\.[a-z][a-z0-9]*)+$")]
    private static partial Regex AppId();

    [GeneratedRegex("""appId:\s*['"]([^'"]+)['"]""")]
    private static partial Regex ConfiguredId();

    [GeneratedRegex(@"^(import\s.*|\}\s*from\s.*)\r?\n", RegexOptions.Multiline)]
    private static partial Regex ImportLine();

    [GeneratedRegex(@"(\r?\n)?(//[^\n]*Android app[^\n]*\n)?[^\n]*import\('\./android'\)[^\n]*\n")]
    private static partial Regex Added();

    public static void RequireId(string appId)
    {
        if (!AppId().IsMatch(appId))
            throw new ArgumentException($"'{appId}' is no app ID: at least two parts of lower-case letters and digits with dots between them, e.g. com.acme.shop.");
    }

    /// <summary>The template in the framework's folder <paramref name="framework"/>; null: that version has none.</summary>
    public static string? TemplateIn(string framework)
        => Path.Combine(framework, ProjectScaffolder.Templates, "Android") is var folder && Directory.Exists(folder) ? folder : null;

    internal static bool IsIn(string client) => Directory.Exists(Path.Combine(client, "android")) || File.Exists(Config(client));

    /// <summary>The image the app's icon is made of.</summary>
    public static string Icon(string client) => Path.Combine(client, "android", "app", "src", "main", "res", "drawable-nodpi", "app_icon.png");

    private static string Config(string client) => Path.Combine(client, "capacitor.config.ts");

    /// <summary>Adds the app; gives what was done.</summary>
    public static IReadOnlyList<string> Add(string projectFile, string appId)
    {
        RequireId(appId);
        var client = WebApp.RequireClient(projectFile);
        if (IsIn(client))
            throw new ArgumentException("The project has an Android app already.");
        var template = Template(projectFile);
        var name = NotProjectLoader.Parse(File.ReadAllText(projectFile)).Name;
        ProjectDetails.RequireName(name);   // it goes into the app's files as it is
        var main = Path.Combine(client, "src", "main.tsx");
        if (!File.Exists(main))
            throw new ArgumentException("The client has no src/main.tsx, which loads the app's part.");
        var server = UiDesign.AppUrl(Path.GetDirectoryName(Path.GetFullPath(projectFile))!) ?? "http://localhost:5000";
        string Fill(string text) => text.Replace("__AppId__", appId).Replace("__Name__", name).Replace("__Server__", server)
            .Replace("__Port__", new Uri(server).Port.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // What is wrong is said before anything is written.
        var web = Path.GetDirectoryName(client)!;
        var files = Files(template, web);
        var merged = new Dictionary<string, string>();
        foreach (var (source, target) in files.Where(f => File.Exists(f.Target)))
        {
            if (Path.GetExtension(target) != ".json")
                throw new ArgumentException($"{WebApp.Relative(projectFile, target)} exists already, the Android app needs a file of that name.");
            var text = File.ReadAllText(target);
            var json = JsonFile.Parse(target, text);
            JsonFile.Merge(json, JsonFile.Parse(source, Fill(File.ReadAllText(source))), Sorted);
            merged[target] = JsonFile.Text(json, text);
        }
        var code = File.ReadAllText(main);
        var newLine = code.Contains("\r\n") ? "\r\n" : "\n";
        var last = ImportLine().Matches(code).LastOrDefault();
        merged[main] = code.Insert(last == null ? 0 : last.Index + last.Length, $"{newLine}{Comment}{newLine}{Import}{newLine}");
        var icon = WebApp.LargeIcon(projectFile)
            ?? Path.Combine(template, "..", "Application", "__Name__.Web", "ClientApp", "public", "icon-512.png");

        var log = new List<string>();
        foreach (var (source, target) in files.Where(f => !merged.ContainsKey(f.Target)))
        {
            ProjectScaffolder.CopyTemplate(source, target, Fill);
            log.Add($"+ {WebApp.Relative(projectFile, target)}");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Icon(client))!);
        File.Copy(icon, Icon(client));
        log.Add($"+ {WebApp.Relative(projectFile, Icon(client))}");
        new DiskStore().Write(merged);
        log.AddRange(merged.Keys.Select(f => $"~ {WebApp.Relative(projectFile, f)}"));
        if (!Directory.EnumerateFiles(web, "Program.cs").Any(f => File.ReadAllText(f).Contains("Not:Security")))
            log.Add("Program.cs does not read Not:Security from the settings: bind it in AddNotSecurity, else the app cannot sign in (see the template's Program.cs).");
        return log;
    }

    /// <summary>Removes the app with everything in its folder; gives what was done.</summary>
    public static IReadOnlyList<string> Remove(string projectFile)
    {
        var client = WebApp.RequireClient(projectFile);
        if (!IsIn(client))
            throw new ArgumentException("The project has no Android app.");
        var android = Path.Combine(client, "android");
        // Without its key, an app in the store can never be updated again.
        if (Directory.Exists(android) && Directory.EnumerateFiles(android, "*", SearchOption.AllDirectories)
                .FirstOrDefault(f => Path.GetExtension(f).ToLowerInvariant() is ".jks" or ".keystore" or ".p12") is { } key)
            throw new ArgumentException($"{WebApp.Relative(projectFile, key)} may be the key the app is signed with. Move it out of the folder first.");
        var appId = File.Exists(Config(client)) ? ConfiguredId().Match(File.ReadAllText(Config(client))).Groups[1].Value : "";
        var files = Files(Template(projectFile), Path.GetDirectoryName(client)!)
            .Where(f => File.Exists(f.Target) && !f.Target.StartsWith(android + Path.DirectorySeparatorChar, StringComparison.Ordinal)).ToList();
        var changed = new Dictionary<string, string>();
        foreach (var (source, target) in files.Where(f => Path.GetExtension(f.Target) == ".json"))
        {
            var text = File.ReadAllText(target);
            var json = JsonFile.Parse(target, text);
            JsonFile.Remove(json, JsonFile.Parse(source, File.ReadAllText(source).Replace("__AppId__", appId)));
            changed[target] = JsonFile.Text(json, text);
        }
        var main = Path.Combine(client, "src", "main.tsx");
        if (File.Exists(main) && File.ReadAllText(main) is var code && Added().IsMatch(code))
            changed[main] = Added().Replace(code, "", 1);

        // First the folder: if a build still uses it, nothing else is gone and removing can be tried again.
        if (Directory.Exists(android))
            Directory.Delete(android, recursive: true);
        var log = new List<string> { $"- {WebApp.Relative(projectFile, android)}" };
        new DiskStore().Write(changed);
        foreach (var (_, target) in files.Where(f => !changed.ContainsKey(f.Target)))
        {
            File.Delete(target);
            log.Add($"- {WebApp.Relative(projectFile, target)}");
        }
        return [.. log, .. changed.Keys.Select(f => $"~ {WebApp.Relative(projectFile, f)}")];
    }

    /// <summary>The template of the framework version the project builds on, not of this designer.</summary>
    private static string Template(string projectFile)
        => NotProjectLoader.Resolve(projectFile, ModuleCatalog.Restored(projectFile)).References
            .Select(r => TemplateIn(Path.GetDirectoryName(r.Path)!)).FirstOrDefault(t => t != null)
            ?? throw new ArgumentException("The project's framework version has no Android app (Templates/Android): update the framework first.");

    private static List<(string Source, string Target)> Files(string template, string web)
        => [.. Directory.EnumerateFiles(template, "*", SearchOption.AllDirectories).Select(f => (f, Path.Combine(web, Path.GetRelativePath(template, f))))];
}
