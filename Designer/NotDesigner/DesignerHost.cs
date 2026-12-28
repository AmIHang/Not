using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Not.Schema;

namespace Not.Designer;

/// <summary>
/// How <c>not designer</c> runs: the project to open (its file or folder), the port (none: <see cref="DesignerHost.DefaultPort"/>,
/// else a free one), whether to open the browser, and the rest for the host (e.g. --urls).
/// </summary>
public sealed record DesignerOptions(string? Project = null, int? Port = null, bool Browser = true, string[]? HostArgs = null)
{
    public static DesignerOptions Parse(string[] args)
    {
        string? project = null;
        int? port = null;
        var browser = true;
        var host = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--no-browser")
                browser = false;
            else if (arg == "--port" && i + 1 < args.Length && int.TryParse(args[i + 1], out var given))
                (port, i) = (given, i + 1);
            else if (arg.StartsWith('-'))
            {
                // The host's own, e.g. --urls http://localhost:5000 or --urls=...
                host.Add(arg);
                if (!arg.Contains('=') && i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                    host.Add(args[++i]);
            }
            else if (project == null)
                project = arg;
            else
                throw new ArgumentException($"One project at a time: '{project}' or '{arg}'.");
        }
        return new DesignerOptions(project, port, browser, [.. host]);
    }
}

/// <summary>
/// The designer: a web app on this machine (it writes project files and runs git, so it listens on localhost only).
/// Every run is a designer of its own, so several can run at once, e.g. of different framework versions; one designer
/// also shows several projects at once, one per browser tab (the project is in the page's address).
/// </summary>
public static class DesignerHost
{
    public const int DefaultPort = 5190;

    public static async Task<int> RunAsync(string[] args)
    {
        DesignerOptions options;
        try
        {
            options = DesignerOptions.Parse(args);
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
        var app = Build(options);
        await app.StartAsync();
        var url = app.Urls.FirstOrDefault()?.TrimEnd('/') ?? $"http://localhost:{DefaultPort}";
        Console.WriteLine($"Not designer {Framework.Version}: {url} (Ctrl+C stops it)");
        if (options.Browser)
            Browser.Open(options.Project == null ? url : $"{url}/?project={Uri.EscapeDataString(Path.GetFullPath(options.Project))}");
        await app.WaitForShutdownAsync();
        return 0;
    }

    /// <summary>The designer's web app; <paramref name="recent"/>: where it keeps the projects opened last (default: the user's).</summary>
    public static WebApplication Build(DesignerOptions options, RecentProjects? recent = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = options.HostArgs ?? [],
            // Installed as a tool, the client and the settings are next to the program; run from the framework's folder
            // (not.cmd, not.sh), they are in its source; either way wherever it is started.
            ContentRootPath = ClientRoot(),
        });
        if (builder.Configuration["urls"] == null && builder.Configuration["ASPNETCORE_URLS"] == null)
            builder.WebHost.UseUrls($"http://localhost:{options.Port ?? FreePort()}");
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        var app = builder.Build();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        Map(app.MapGroup("/api"), builder.Configuration, recent ?? RecentProjects.ForUser(), app.Lifetime);
        app.MapFallbackToFile("index.html");
        return app;
    }

    /// <summary>The folder with the client (wwwroot): next to the program, else the designer's source in the framework's folder.</summary>
    private static string? ClientRoot()
    {
        if (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot")))
            return AppContext.BaseDirectory;
        var source = Framework.Root() is { } root ? Path.Combine(root, "Designer", "NotDesigner") : null;
        return source != null && Directory.Exists(Path.Combine(source, "wwwroot")) ? source : null;
    }

    /// <summary><see cref="DefaultPort"/> while it is free, else one the system has free.</summary>
    private static int FreePort()
    {
        foreach (var port in new[] { DefaultPort, 0 })
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                var free = ((IPEndPoint)listener.LocalEndpoint).Port;
                listener.Stop();
                return free;
            }
            catch (SocketException)
            {
                // taken: another designer, say
            }
        throw new InvalidOperationException("No free port on this machine.");
    }

    private static void Map(RouteGroupBuilder api, IConfiguration configuration, RecentProjects recent, IHostApplicationLifetime lifetime)
    {
        // What a new project starts with: the framework this designer belongs to, as a folder and as its git repository.
        api.MapGet("/defaults", () =>
        {
            var framework = Framework.Root();
            return Results.Ok(new
            {
                folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                frameworkPath = framework,
                // The framework version this designer belongs to (NotDesigner.csproj stamps it).
                version = Framework.Version,
                // Installed as a tool, outside of the framework's folder: the repository it was built from.
                git = framework == null ? Framework.Repository : Framework.Origin(framework),
            });
        });

        // The oldest framework release new projects may be made for (Designer:OldestFrameworkVersion); none: every release.
        var oldest = Version.TryParse(configuration["Designer:OldestFrameworkVersion"], out var configured) ? configured : null;

        // The framework's versions in a repository: release branches, with experimental ones also main and the others.
        api.MapGet("/versions", (string git, bool? experimental) => Answer(() => FrameworkVersions.Of(git, experimental == true, oldest)));

        var store = new DiskStore();
        api.MapGet("/project", (string path) => Answer(() => ProjectSummary.Open(path)));

        api.MapPost("/project", (NewProject project, CancellationToken cancel) => AnswerAsync(async () =>
        {
            if (project.Framework.Git != null && project.Framework.Branch is { } branch && !FrameworkVersions.IsSupported(branch, oldest))
                throw new ArgumentException($"Version {branch[FrameworkVersions.ReleasePrefix.Length..]} is older than the oldest this designer supports ({oldest}).");
            var log = new List<string>();
            var file = ProjectScaffolder.Create(project, log.Add);
            // An application's first update script, which creates its database (a template without the command has none).
            if (project.Kind == ProjectKind.Application && SchemaDesign.WebProject(file) != null)
                try
                {
                    log.Add($"+ SchemaUpdates/{await SchemaDesign.InitAsync(file, cancel)}");
                }
                catch (InvalidOperationException e)
                {
                    log.Add($"The first update script was not written ({e.Message.Split('\n')[0]}): write it in the designer's Model tab (Update schema).");
                }
            return new { project = ProjectSummary.Open(file), log };
        }));

        // The project's name, version, description, accent colour and languages.
        api.MapPut("/project", (ProjectChange change) => Answer(() => ProjectDetails.Save(change, store)));
        // The icon of the project's application.
        api.MapGet("/icon", IResult (string path) => WebApp.IconFile(ProjectFile(path)) is { } icon ? Results.File(icon, "image/png") : Results.NotFound());
        api.MapPut("/icon", (IconChange change) => Answer(() => Changed(change.Path, file => WebApp.SetIcon(file, change.Small, change.Large))));
        // Its Android app.
        object Changed(string path, Func<string, IReadOnlyList<string>> work)
        {
            var file = NotProjectLoader.FileIn(path);
            var log = work(file);
            return new { project = ProjectSummary.Open(file), log };
        }
        api.MapPost("/android", (AndroidAppChange change) => Answer(() => Changed(change.Path, file => AndroidApp.Add(file, change.AppId))));
        api.MapDelete("/android", (string path) => Answer(() => Changed(path, AndroidApp.Remove)));
        // The languages a project may name.
        api.MapGet("/languages", () => Languages.Value);

        // The projects opened last, shared by every designer of the user (also those running at the same time).
        api.MapGet("/recent", () => Answer(recent.List));
        api.MapPost("/recent", (RecentProject project) => Answer(() => recent.Add(project)));
        api.MapDelete("/recent", (string path) => Answer(() => recent.Remove(path)));

        // A change of the project's files (by an editor, an AI agent, git or another designer): an event, so the page can load them again.
        api.MapGet("/watch", IResult (string path, HttpContext http) =>
        {
            IReadOnlyList<string> folders;
            try
            {
                folders = ProjectWatch.Folders(path);
            }
            catch (Exception e) when (e is ModelDefinitionException or ArgumentException or IOException)
            {
                return Results.Problem(e.Message, statusCode: 400);
            }
            var cancel = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, lifetime.ApplicationStopping).Token;
            return TypedResults.ServerSentEvents(ProjectWatch.ChangesAsync(folders, cancel), eventType: "changed");
        });

        // The package sources of a project (its nuget.config and the user's), to add modules from.
        string ProjectFile(string path) => NotProjectLoader.FileIn(path);
        string Root(string path) => Path.GetDirectoryName(ProjectFile(path))!;
        api.MapGet("/sources", (string path) => Answer(() => ModuleCatalog.Sources(Root(path))));
        api.MapPost("/sources", (SourceChange change) => Answer(() =>
        {
            ModuleCatalog.AddSource(Root(change.Path), change.Name, change.Url);
            return ModuleCatalog.Sources(Root(change.Path));
        }));
        api.MapDelete("/sources", (string path, string name) => Answer(() =>
        {
            ModuleCatalog.RemoveSource(Root(path), name);
            return ModuleCatalog.Sources(Root(path));
        }));

        // Modules of the project's sources, and adding one to the project.
        api.MapGet("/modules", (string path, string? q, bool? prerelease, CancellationToken cancel) => AnswerAsync(async () =>
        {
            var (modules, problems) = await ModuleCatalog.SearchAsync(Root(path), q, prerelease == true, cancel);
            return new { modules, problems };
        }));
        api.MapPost("/modules", (ModuleChange change, CancellationToken cancel) => AnswerAsync(async () =>
        {
            var file = ProjectFile(change.Path);
            var log = await ModuleCatalog.AddAsync(file, change.Id, change.Version, cancel);
            return new { project = ProjectSummary.Open(file), log };
        }));
        // Once begun it is carried through, also when the page is closed meanwhile.
        api.MapDelete("/modules", (string path, string id) => AnswerAsync(async () =>
        {
            var file = ProjectFile(path);
            var log = await ModuleCatalog.RemoveAsync(file, id, store, lifetime.ApplicationStopping);
            return new { project = ProjectSummary.Open(file), log };
        }));

        // The model as the designer draws it, and saving a layer's classes and sheets.
        api.MapGet("/model", (string path) => Answer(() => ModelDesign.Load(path)));
        api.MapPost("/model", (ModelChange change) => Answer(() =>
        {
            var (model, written) = ModelDesign.Save(change, store);
            return new { model, written };
        }));

        // The UI of a layer as the designer edits it, and saving it.
        api.MapGet("/ui", (string path, string? layer, string? kind) => Answer(() => UiDesign.Load(path, layer, kind)));
        api.MapPost("/ui", (UiChange change) => Answer(() =>
        {
            var (ui, written) = UiDesign.Save(change, store);
            return new { ui, written };
        }));

        // After a change of the model, the modules or the languages: the application's next update script, if the schema changed. The change is
        // saved by then, so the script is written also when the page is closed meanwhile.
        api.MapPost("/schema", (ScriptUpdate update) => AnswerAsync(() => SchemaDesign.UpdateAsync(ProjectFile(update.Path), update.Asked, lifetime.ApplicationStopping)));
    }

    // What the user can fix (a name, a path, a file) comes back as a problem with its message.
    /// <summary>The languages a project may name (see <see cref="NotProjectDefinition.Languages"/>), by their English name.</summary>
    private static readonly Lazy<IReadOnlyList<LanguageName>> Languages = new(() =>
        [.. CultureInfo.GetCultures(CultureTypes.NeutralCultures).Where(c => Regex.IsMatch(c.Name, NotProjectLoader.LanguagePattern))
            .Select(c => new LanguageName(c.Name, c.EnglishName)).DistinctBy(l => l.Code).OrderBy(l => l.Name, StringComparer.Ordinal)]);

    private static IResult Answer<T>(Func<T> work) => AnswerAsync(() => Task.FromResult(work())).GetAwaiter().GetResult();

    private static async Task<IResult> AnswerAsync<T>(Func<Task<T>> work)
    {
        try
        {
            return Results.Ok(await work());
        }
        catch (Exception e) when (Problems.IsUsers(e))
        {
            return Results.Problem(e.Message, statusCode: 400);
        }
    }
}

/// <summary>Errors the user can fix (a name, a path, a file), as opposed to bugs.</summary>
internal static class Problems
{
    public static bool IsUsers(Exception e) => e is ModelDefinitionException or ArgumentException or IOException or InvalidOperationException
        or UnauthorizedAccessException or YamlDotNet.Core.YamlException or NuGet.Protocol.Core.Types.FatalProtocolException;
}

/// <summary>A source to add to the project <see cref="Path"/> (its file or folder).</summary>
internal sealed record SourceChange(string Path, string Name, string Url);

/// <summary>A module to add to the project <see cref="Path"/>: its package id and version.</summary>
internal sealed record ModuleChange(string Path, string Id, string Version);

/// <summary>The project <see cref="Path"/> whose update scripts shall cover its model; <see cref="Asked"/>: by the user, not by a save.</summary>
internal sealed record ScriptUpdate(string Path, bool Asked = false);

/// <summary>Opens a page in the user's browser; where none opens, the address is written for the user to open.</summary>
internal static class Browser
{
    public static void Open(string url)
    {
        try
        {
            var start = OperatingSystem.IsWindows() ? new ProcessStartInfo(url) { UseShellExecute = true }
                : new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { url } };
            using var _ = Process.Start(start);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            Console.WriteLine($"Open it in a browser: {url}");
        }
    }
}

/// <summary>
/// The framework the tool belongs to: its version and repository (stamped when it is built, see NotDesigner.csproj), and
/// while it runs from the framework's folder, that folder and its repository's origin.
/// </summary>
public static class Framework
{
    private static string? Stamp(string key) => typeof(Framework).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == key)?.Value;

    /// <summary>e.g. 1.2, or main (a0bc4cd).</summary>
    public static string Version { get; } = Stamp("NotVersion") ?? "unknown";

    /// <summary>The repository the tool was built from, e.g. https://github.com/owner/Not.</summary>
    public static string? Repository { get; } = Stamp("NotRepository");

    /// <summary>The folder with not.notproject above the program, while it runs from the framework's folder.</summary>
    public static string? Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "not" + NotProjectLoader.Extension)))
                return dir.FullName;
        return null;
    }

    public static string? Origin(string folder)
    {
        try
        {
            var start = new ProcessStartInfo("git", ["remote", "get-url", "origin"]) { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
            using var git = Process.Start(start)!;
            var url = git.StandardOutput.ReadToEnd().Trim();
            git.WaitForExit();
            return git.ExitCode == 0 && url != "" ? url : null;
        }
        catch (Win32Exception)
        {
            return null;   // no git on this machine
        }
    }
}
