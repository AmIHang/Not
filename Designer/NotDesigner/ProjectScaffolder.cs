using System.Diagnostics;
using System.Text.RegularExpressions;
using Not.Schema;

namespace Not.Designer;

public enum ProjectDatabase { Sqlite, PostgreSql }

/// <summary>An application is hosted (a model and a web host); a module only gives layers to other projects.</summary>
public enum ProjectKind { Application, Module }

/// <summary>
/// Where a new project gets the framework from: a git repository (<see cref="Git"/>, on <see cref="Branch"/>, e.g. a
/// release branch), added as a submodule in lib/not; else an existing folder (<see cref="Path"/>), e.g. a clone next to it.
/// </summary>
public sealed record FrameworkSource(string? Path = null, string? Git = null, string? Branch = null);

/// <summary>A new project <see cref="Name"/> in a folder of that name in <see cref="Folder"/>; <see cref="Database"/> and <see cref="AndroidAppId"/> (null: no Android app, see <see cref="AndroidApp"/>) only for an application.</summary>
public sealed record NewProject(string Folder, string Name, string? Namespace, ProjectDatabase Database, FrameworkSource Framework,
    ProjectKind Kind = ProjectKind.Application, string? AndroidAppId = null);

/// <summary>
/// Creates a Not project from the templates of its framework version: an application builds and runs at once (a model
/// project with an empty layer on the framework's Security layer and a web host with the client), a module has its
/// project file and a model project that checks its layers.
/// </summary>
public static partial class ProjectScaffolder
{
    public const string Submodule = "lib/not";
    /// <summary>Where a framework version keeps the files of a new project, one folder per kind (Application, Module).</summary>
    public const string Templates = "Templates";

    [GeneratedRegex("^[A-Z][A-Za-z0-9]*$")]
    private static partial Regex ProjectName();

    [GeneratedRegex(@"^[A-Za-z_]\w*(\.[A-Za-z_]\w*)*$")]
    private static partial Regex NamespaceName();

    /// <summary>Creates the project and gives the path of its project file; <paramref name="log"/> hears what it does.</summary>
    public static string Create(NewProject project, Action<string>? log = null)
    {
        log ??= _ => { };
        var ns = string.IsNullOrWhiteSpace(project.Namespace) ? project.Name : project.Namespace.Trim();
        Require(ProjectName().IsMatch(project.Name), "The name starts with a capital letter and has letters and digits only, e.g. Shop.");
        Require(NamespaceName().IsMatch(ns), $"'{ns}' is no namespace, e.g. Shop or Acme.Shop.");
        var android = project.Kind == ProjectKind.Application ? project.AndroidAppId : null;
        if (android != null)
            AndroidApp.RequireId(android);
        Require(Directory.Exists(project.Folder), $"The folder '{project.Folder}' does not exist.");
        var root = System.IO.Path.GetFullPath(System.IO.Path.Combine(project.Folder, project.Name));
        Require(!Directory.Exists(root) || !Directory.EnumerateFileSystemEntries(root).Any(), $"'{root}' exists and is not empty.");
        Directory.CreateDirectory(root);

        string framework, origin;
        if (project.Framework.Git is { Length: > 0 } git)
        {
            log("git init");
            Git(root, "init");
            log($"git submodule add {git} {Submodule}");
            // protocol.file.allow: a repository on this machine may be the source, too.
            Git(root, ["-c", "protocol.file.allow=always", "submodule", "add",
                .. project.Framework.Branch is { Length: > 0 } b ? new[] { "-b", b } : [], git, Submodule]);
            framework = Submodule;
            origin = $", git: {git}{(project.Framework.Branch is { Length: > 0 } branch ? $", branch: {branch}" : "")}";
        }
        else
        {
            Require(project.Framework.Path is { Length: > 0 }, "Give the framework's git repository or its folder.");
            var relative = System.IO.Path.GetRelativePath(root, System.IO.Path.GetFullPath(project.Framework.Path!));
            framework = relative.Replace('\\', '/');
            origin = "";
        }
        var frameworkFile = System.IO.Path.Combine(root, framework, "not" + NotProjectLoader.Extension);
        Require(File.Exists(frameworkFile), $"'{framework}' holds no framework (not{NotProjectLoader.Extension}).");
        // The framework by its id, at least in the version the project is made with.
        var made = NotProjectLoader.Parse(File.ReadAllText(frameworkFile));
        var reference = $"{{ {(made.Id is { } id ? $"id: {id}, " : "")}name: {made.Name}, path: {framework}{(made.Version is { } v ? $", version: {v}" : "")}{origin} }}";
        var version = NotVersion.TryParse(made.Version, out var parsed) ? parsed : new NotVersion(0, 0, 0);
        // Where a release gets the framework's packages: the host of its repository (see PackageHost).
        var host = PackageHost.Of(project.Framework.Git ?? Origin(System.IO.Path.Combine(root, framework))) ?? PackageHost.Unknown;

        // Paths to the framework from the project's sub folders; one on another drive stays absolute.
        var rooted = System.IO.Path.IsPathRooted(framework);
        var tokens = new Dictionary<string, string>
        {
            ["__Id__"] = Guid.NewGuid().ToString(),
            ["__Name__"] = project.Name,
            ["__name__"] = project.Name.ToLowerInvariant(),
            ["__Namespace__"] = ns,
            ["__CidPrefix__"] = Random.Shared.Next(1000, 32000).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["__Port__"] = Random.Shared.Next(5200, 5900).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["__Reference__"] = reference,
            ["__Not__"] = framework,
            ["__NotFromSub__"] = rooted ? framework : "../" + framework,
            ["__NotFromClient__"] = rooted ? framework : "../../" + framework,
            ["__NotVersion__"] = version.ToString(),
            ["__NotNextFeature__"] = new NotVersion(version.Major, version.Feature + 1, 0).ToString(),
            ["__FrameworkFeed__"] = host.NuGetFeed,
            ["__NpmRegistry__"] = host.NpmRegistry,
            ["__NpmScope__"] = host.NpmScope,
            ["__DbProject__"] = project.Database == ProjectDatabase.Sqlite ? "NotSqlite" : "NotPgSql",
            ["__DbPackage__"] = project.Database == ProjectDatabase.Sqlite ? "Sqlite" : "PgSql",
            ["__DbNamespace__"] = project.Database == ProjectDatabase.Sqlite ? "Not.Sqlite" : "Not.PgSql",
            ["__DbSetup__"] = (project.Database == ProjectDatabase.Sqlite ? "AddNotSQLite" : "AddNotPgSql")
                + $"<{ns}.{project.Name}Model>(builder.Configuration.GetConnectionString(\"{project.Name}\")!)",
            ["__ConnectionString__"] = project.Database == ProjectDatabase.Sqlite
                ? $"Data Source={project.Name.ToLowerInvariant()}.db"
                : $"Host=localhost;Database={project.Name.ToLowerInvariant()};Username=postgres",
        };
        string Fill(string text) => tokens.Aggregate(text, (t, token) => t.Replace(token.Key, token.Value, StringComparison.Ordinal));

        // The templates of the framework version the project is made for, not of this designer.
        var templates = System.IO.Path.Combine(root, framework, Templates, project.Kind.ToString());
        Require(Directory.Exists(templates), $"The framework in '{framework}' has no templates for a new {project.Kind.ToString().ToLowerInvariant()} ({Templates}/{project.Kind}); this designer does not support that version.");
        Require(android == null || AndroidApp.TemplateIn(System.IO.Path.Combine(root, framework)) != null,
            $"The framework in '{framework}' has no Android app ({Templates}/Android): choose a later version, or create the project without it.");
        foreach (var source in Directory.EnumerateFiles(templates, "*", SearchOption.AllDirectories))
        {
            var relative = System.IO.Path.GetRelativePath(templates, source).Replace('\\', '/');
            CopyTemplate(source, System.IO.Path.Combine(root, Fill(relative)), Fill);
            log($"+ {Fill(relative)}");
        }

        var file = System.IO.Path.Combine(root, project.Name.ToLowerInvariant() + NotProjectLoader.Extension);
        // The package references the build would write, so its first build need not write them and ask for another.
        PackageReferences.Update(NotProjectLoader.Parse(File.ReadAllText(file)), System.IO.Path.ChangeExtension(file, ".packages.props"));
        if (android != null)
            foreach (var line in AndroidApp.Add(file, android))
                log(line);
        NotProjectLoader.Resolve(file).Merge();   // what the build will do: fails here, not in the user's first build
        return file;
    }

    /// <summary>Copies a file of the templates with its placeholders filled; a binary one (e.g. an icon) as it is.</summary>
    internal static void CopyTemplate(string source, string target, Func<string, string> fill)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        if (File.ReadAllBytes(source) is var bytes && bytes.Contains((byte)0))
            File.WriteAllBytes(target, bytes);
        else
            File.WriteAllText(target, fill(File.ReadAllText(source)));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(target, File.GetUnixFileMode(source));   // a script stays one that runs
    }

    /// <summary>The repository a folder's origin is, or null (no git, no origin).</summary>
    private static string? Origin(string folder)
    {
        try
        {
            return Git(folder, "remote", "get-url", "origin").Trim() is { Length: > 0 } url ? url : null;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Runs git in <paramref name="folder"/> and gives what it wrote; fails with git's own message.</summary>
    internal static string Git(string folder, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        // A repository that needs a sign-in fails instead of waiting for one nobody can give.
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var process = Process.Start(start) ?? throw new InvalidOperationException("git does not start; is it installed?");
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {error.Result.Trim()}");
        return output;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ArgumentException(message);
    }
}
