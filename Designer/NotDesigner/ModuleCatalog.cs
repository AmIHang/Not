using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using NuGet.Common;
using NuGet.Configuration;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;
using Not.Schema;

namespace Not.Designer;

/// <summary>A package source of a project; <see cref="InProject"/>: in its nuget.config, else in the user's or the machine's.</summary>
public sealed record ModuleSource(string Name, string Url, bool Enabled, bool InProject);

/// <summary>A module found in the sources: a NotModule package (its id is the project's id), with its versions, newest first.</summary>
public sealed record ModuleFound(string Id, string Name, string? Description, IReadOnlyList<string> Versions, IReadOnlyList<string> Sources);

/// <summary>What a module package holds: its project and its layers (the last one its top layer).</summary>
public sealed record ModulePackage(NotProjectDefinition Project, IReadOnlyList<string> Layers);

/// <summary>
/// The modules a project can take from its package sources, as NuGet configures them for it: its nuget.config and the
/// user's (credentials stay where NuGet keeps them). Modules are packages of type NotModule, whose ids are project ids.
/// </summary>
public static class ModuleCatalog
{
    private static readonly NuGet.Common.ILogger Log = NullLogger.Instance;

    private static ISettings Settings(string root) => NuGet.Configuration.Settings.LoadDefaultSettings(root);

    private static string ConfigFile(string root) => Path.Combine(root, "nuget.config");

    public static IReadOnlyList<ModuleSource> Sources(string root)
    {
        var inProject = File.Exists(ConfigFile(root))
            ? XDocument.Load(ConfigFile(root)).Descendants("packageSources").Elements("add").Select(e => (string?)e.Attribute("key")).ToHashSet()
            : [];
        return [.. new PackageSourceProvider(Settings(root)).LoadPackageSources()
            .Select(s => new ModuleSource(s.Name, s.Source, s.IsEnabled, inProject.Contains(s.Name)))];
    }

    /// <summary>Adds a source to the project's nuget.config (written if missing); its comments stay.</summary>
    public static void AddSource(string root, string name, string url)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
            throw new ArgumentException("A source needs a name and a URL (or folder).");
        var file = ConfigFile(root);
        var config = File.Exists(file) ? XDocument.Load(file, LoadOptions.PreserveWhitespace) : new XDocument(new XElement("configuration"));
        var sources = config.Root!.Element("packageSources") ?? new XElement("packageSources");
        if (sources.Parent == null)
            config.Root.Add(sources);
        if (sources.Elements("add").Any(e => string.Equals((string?)e.Attribute("key"), name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"The project has a source '{name}' already.");
        var source = new XElement("add", new XAttribute("key", name.Trim()), new XAttribute("value", url.Trim()));
        // Below the last source, in its indentation.
        if (sources.Elements().LastOrDefault() is { PreviousNode: XText { Value: var indent } } last && string.IsNullOrWhiteSpace(indent))
            last.AddAfterSelf(new XText(indent), source);
        else
            sources.Add(source);
        config.Save(file);
    }

    public static void RemoveSource(string root, string name)
    {
        var file = ConfigFile(root);
        var config = File.Exists(file) ? XDocument.Load(file, LoadOptions.PreserveWhitespace) : null;
        var source = config?.Descendants("packageSources").Elements("add")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("key"), name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"The project's nuget.config has no source '{name}'; sources of the user are changed with dotnet nuget.");
        source.Remove();
        config!.Save(file);
    }

    /// <summary>The modules of every enabled source that match the text (all for none); a source that fails is skipped and named.</summary>
    public static async Task<(IReadOnlyList<ModuleFound> Modules, IReadOnlyList<string> Problems)> SearchAsync(string root, string? text, bool prerelease,
        CancellationToken cancel = default)
    {
        var found = new Dictionary<string, (IPackageSearchMetadata Package, SortedSet<NuGetVersion> Versions, List<string> Sources)>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        var filter = new SearchFilter(prerelease);
        foreach (var source in new PackageSourceProvider(Settings(root)).LoadPackageSources().Where(s => s.IsEnabled))
            try
            {
                if (await Repository.Factory.GetCoreV3(source).GetResourceAsync<PackageSearchResource>(cancel) is not { } search)
                    continue;
                foreach (var package in await search.SearchAsync(text ?? "", filter, 0, 100, Log, cancel))
                {
                    // Searches do not filter by package type (NotModule): a module's id is a project id, a GUID.
                    if (!Guid.TryParse(package.Identity.Id, out _))
                        continue;
                    if (!found.TryGetValue(package.Identity.Id, out var entry))
                        found[package.Identity.Id] = entry = (package, new SortedSet<NuGetVersion>(), []);
                    foreach (var version in await package.GetVersionsAsync())
                        if (prerelease || !version.Version.IsPrerelease)
                            entry.Versions.Add(version.Version);
                    entry.Versions.Add(package.Identity.Version);
                    entry.Sources.Add(source.Name);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                problems.Add($"{source.Name}: {e.Message}");
            }
        return ([.. found.Values.Select(f => new ModuleFound(f.Package.Identity.Id, string.IsNullOrEmpty(f.Package.Title) ? f.Package.Identity.Id : f.Package.Title,
            f.Package.Description, [.. f.Versions.Reverse().Select(v => v.ToNormalizedString())], f.Sources)).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)], problems);
    }

    /// <summary>The project and layers of a module package, from the first source that has it.</summary>
    public static async Task<ModulePackage> FetchAsync(string root, string id, string version, CancellationToken cancel = default)
    {
        using var cache = new SourceCacheContext();
        foreach (var source in new PackageSourceProvider(Settings(root)).LoadPackageSources().Where(s => s.IsEnabled))
        {
            if (await Repository.Factory.GetCoreV3(source).GetResourceAsync<FindPackageByIdResource>(cancel) is not { } packages)
                continue;
            using var stream = new MemoryStream();
            if (!await packages.CopyNupkgToStreamAsync(id, NuGetVersion.Parse(version), stream, cache, Log, cancel))
                continue;
            stream.Position = 0;
            return Read(new ZipArchive(stream));
        }
        throw new ArgumentException($"No source of the project has the module {id} {version}.");
    }

    /// <summary>The project file under not/ and the layer names of its model files.</summary>
    public static ModulePackage Read(ZipArchive package)
    {
        string Text(ZipArchiveEntry entry)
        {
            using var reader = new StreamReader(entry.Open());
            return reader.ReadToEnd();
        }
        var file = package.Entries.SingleOrDefault(e => e.FullName.StartsWith("not/", StringComparison.Ordinal) && e.FullName.Count(c => c == '/') == 1
                                                         && e.FullName.EndsWith(NotProjectLoader.Extension, StringComparison.Ordinal))
            ?? throw new ArgumentException("The package holds no Not project (not/<name>.notproject); it is no module.");
        var project = NotProjectLoader.Parse(Text(file));
        var layers = project.Layers.Select(l => LayerLoader.Parse(Text(package.GetEntry("not/" + l.Model[0])
            ?? throw new ArgumentException($"The package lacks its model file {l.Model[0]}."))).Name).ToList();
        return new ModulePackage(project, layers);
    }

    /// <summary>
    /// The project files of the module packages a project has restored: the versions of its model project's lock file
    /// (also those the modules bring along), in NuGet's folder of restored packages.
    /// </summary>
    public static IReadOnlyList<string> Restored(string projectFile)
    {
        var root = Path.GetDirectoryName(projectFile)!;
        var folder = SettingsUtility.GetGlobalPackagesFolder(Settings(root));
        var restored = new List<string>();
        foreach (var model in ModelProjects(projectFile))
        {
            var lockFile = Path.Combine(Path.GetDirectoryName(model)!, "packages.lock.json");
            if (!File.Exists(lockFile))
                continue;
            using var json = JsonDocument.Parse(File.ReadAllText(lockFile));
            foreach (var framework in json.RootElement.GetProperty("dependencies").EnumerateObject())
                foreach (var package in framework.Value.EnumerateObject().Where(p => Guid.TryParse(p.Name, out _)))
                    if (package.Value.TryGetProperty("resolved", out var resolved)
                        && Path.Combine(folder, package.Name.ToLowerInvariant(), resolved.GetString()!.ToLowerInvariant(), "not") is var not
                        && Directory.Exists(not))
                        restored.AddRange(Directory.GetFiles(not, "*" + NotProjectLoader.Extension));
        }
        return [.. restored.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Lets the project build on a module of its sources: a reference by id and version in its project file, its top
    /// layer depending on the module's top layer, its package references, and the packages restored (dotnet restore of
    /// its model projects). Gives what it did.
    /// </summary>
    public static async Task<IReadOnlyList<string>> AddAsync(string projectFile, string id, string version, CancellationToken cancel = default)
    {
        var root = Path.GetDirectoryName(projectFile)!;
        var module = await FetchAsync(root, id, version, cancel);
        var log = new List<string>();
        NotVersion.Parse(version, $"Module {module.Project.Name}");
        ProjectEdits.AddReference(projectFile, module.Project.Id ?? Guid.Parse(id), module.Project.Name, version);
        log.Add($"{Path.GetFileName(projectFile)}: builds on {module.Project.Name} {version}");
        var project = NotProjectLoader.Parse(File.ReadAllText(projectFile));
        if (project.Layers.LastOrDefault()?.Model.FirstOrDefault() is { } model && module.Layers.LastOrDefault() is { } layer)
        {
            ProjectEdits.AddDependsOn(Path.Combine(root, model), layer);
            log.Add($"{model}: depends on {layer}");
        }
        await RestoreAsync(projectFile, log, cancel);
        return log;
    }

    /// <summary>
    /// Takes a module out of the project (<see cref="ModuleRemoval"/>), with its package reference, and restores the
    /// packages. Gives what it did.
    /// </summary>
    public static async Task<IReadOnlyList<string>> RemoveAsync(string projectFile, string identity, IProjectStore store, CancellationToken cancel = default)
    {
        var log = ModuleRemoval.Remove(projectFile, identity, store).ToList();
        await RestoreAsync(projectFile, log, cancel);
        return log;
    }

    /// <summary>Writes the package references of the project file and restores the packages of its model projects.</summary>
    private static async Task RestoreAsync(string projectFile, List<string> log, CancellationToken cancel)
    {
        var root = Path.GetDirectoryName(projectFile)!;
        PackageReferences.Update(NotProjectLoader.Parse(File.ReadAllText(projectFile)), Path.ChangeExtension(projectFile, ".packages.props"));
        foreach (var csproj in ModelProjects(projectFile))
        {
            log.Add($"dotnet restore {Path.GetRelativePath(root, csproj)}");
            var restore = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("dotnet", ["restore", csproj])
                { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = root })!;
            var error = restore.StandardError.ReadToEndAsync(cancel);
            var output = await restore.StandardOutput.ReadToEndAsync(cancel);
            await restore.WaitForExitAsync(cancel);
            if (restore.ExitCode != 0)
                throw new InvalidOperationException($"dotnet restore failed: {(await error + output).Trim()}");
        }
    }

    /// <summary>The model projects that build the project file (NotProject in them names it).</summary>
    public static IEnumerable<string> ModelProjects(string projectFile)
    {
        var name = Path.GetFileName(projectFile);
        return Directory.EnumerateFiles(Path.GetDirectoryName(projectFile)!, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}lib{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && File.ReadAllText(p) is var text && text.Contains("<NotProject>", StringComparison.Ordinal) && text.Contains(name, StringComparison.OrdinalIgnoreCase));
    }
}
