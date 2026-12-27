using System.Text.Json.Serialization;
using Not.Designer;
using Not.Schema;

// The designer runs on this machine only: it writes project files and runs git, so it listens on localhost.
var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["urls"] == null && builder.Configuration["ASPNETCORE_URLS"] == null)
    builder.WebHost.UseUrls("http://localhost:5190");
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

var api = app.MapGroup("/api");

// What a new project starts with: the framework this designer belongs to, as a folder and as its git repository.
api.MapGet("/defaults", () =>
{
    var framework = Framework.Root();
    return Results.Ok(new
    {
        folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        frameworkPath = framework,
        // The framework version this designer belongs to (NotDesigner.csproj stamps it).
        version = typeof(Framework).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .OfType<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "NotVersion")?.Value,
        git = framework == null ? null : Framework.Origin(framework),
    });
});

// The oldest framework release new projects may be made for (Designer:OldestFrameworkVersion); none: every release.
var oldest = Version.TryParse(builder.Configuration["Designer:OldestFrameworkVersion"], out var configured) ? configured : null;

// The framework's versions in a repository: release branches, with experimental ones also main and the others.
api.MapGet("/versions", (string git, bool? experimental) => Answer(() => FrameworkVersions.Of(git, experimental == true, oldest)));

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
            log.Add($"+ SchemaUpdates/{(await SchemaDesign.WriteAsync(file, "Init", cancel))["file"]}");
        }
        catch (InvalidOperationException e)
        {
            log.Add($"The first update script was not written ({e.Message.Split('\n')[0]}): create it in the Database panel.");
        }
    return new { project = ProjectSummary.Open(file), log };
}));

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

// The model as the designer draws it, and saving a layer's classes and sheets.
var store = new DiskStore();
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

// The update scripts of an application: what a next one would change, and writing it (the project's web app does both).
api.MapGet("/schema", (string path, CancellationToken cancel) => AnswerAsync(() => SchemaDesign.PendingAsync(ProjectFile(path), cancel)));
api.MapPost("/schema", (ScriptChange change, CancellationToken cancel) => AnswerAsync(() => SchemaDesign.WriteAsync(ProjectFile(change.Path), change.Name, cancel)));

app.MapFallbackToFile("index.html");
app.Run();

// What the user can fix (a name, a path, a file) comes back as a problem with its message.
static IResult Answer<T>(Func<T> work) => AnswerAsync(() => Task.FromResult(work())).GetAwaiter().GetResult();

static async Task<IResult> AnswerAsync<T>(Func<Task<T>> work)
{
    try
    {
        return Results.Ok(await work());
    }
    catch (Exception e) when (e is ModelDefinitionException or ArgumentException or IOException or InvalidOperationException or UnauthorizedAccessException
                                  or YamlDotNet.Core.YamlException or NuGet.Protocol.Core.Types.FatalProtocolException)
    {
        return Results.Problem(e.Message, statusCode: 400);
    }
}

/// <summary>A source to add to the project <see cref="Path"/> (its file or folder).</summary>
internal sealed record SourceChange(string Path, string Name, string Url);

/// <summary>A module to add to the project <see cref="Path"/>: its package id and version.</summary>
internal sealed record ModuleChange(string Path, string Id, string Version);

/// <summary>A next update script of the project <see cref="Path"/>, by its name (e.g. AddPhone).</summary>
internal sealed record ScriptChange(string Path, string Name);

/// <summary>The framework the designer is part of: the folder with not.notproject above it, and that repository's origin.</summary>
internal static class Framework
{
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
            var start = new System.Diagnostics.ProcessStartInfo("git", ["remote", "get-url", "origin"]) { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
            using var git = System.Diagnostics.Process.Start(start)!;
            var url = git.StandardOutput.ReadToEnd().Trim();
            git.WaitForExit();
            return git.ExitCode == 0 && url != "" ? url : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;   // no git on this machine
        }
    }
}
