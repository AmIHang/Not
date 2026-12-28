using System.Text.RegularExpressions;
using Microsoft.Extensions.FileSystemGlobbing;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Not.Schema;

/// <summary>
/// A Not project (a <c>.notproject</c> file): its layers and the projects it builds on. The designer creates and edits
/// it; the build reads it (<c>NotProject</c> in the model project). Paths are relative to the file.
/// </summary>
public class NotProjectDefinition
{
    public const string Application = "application";
    public const string Module = "module";
    /// <summary>The id of the framework (not.notproject), which every project builds on.</summary>
    public static readonly Guid Framework = Guid.Parse("9f5b1f3d-4da9-4861-a6e8-c9c9e23e85b2");

    /// <summary>
    /// What the project is known by, wherever it comes from: a GUID the designer gives it once. Two projects of the
    /// same name are different projects when their ids differ. Without, its name.
    /// </summary>
    public Guid? Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>
    /// "application" (the default): hosted on its own, with any number of modules below it, and itself one that other
    /// projects may build on. "module": only built on by other projects (like Security), never hosted.
    /// </summary>
    public string? Kind { get; set; }

    /// <summary>The id, else the name: how references and the loader tell projects apart.</summary>
    [YamlIgnore] public string Identity => Id?.ToString() ?? Name;
    /// <summary>The project's own version, e.g. 1.2.0; the framework's version is the branch of its reference.</summary>
    public string? Version { get; set; }
    /// <summary>What the project is for, in one or several lines; its package has it as its description.</summary>
    public string? Description { get; set; }
    /// <summary>
    /// The languages of the application, as codes: [en, de, fr]. The first is the invariant language, the one texts
    /// without a language ("") are in, which every other language falls back to; the others follow in the order they
    /// are shown in. The project that is hosted decides, not the modules it uses. Without: en, then de.
    /// </summary>
    public List<string> Languages { get; set; } = [];
    /// <summary>The languages of a project that names none.</summary>
    public static IReadOnlyList<string> DefaultLanguages { get; } = ["en", "de"];
    /// <summary>Projects whose layers this one may build on, e.g. the framework.</summary>
    public List<NotProjectReference> References { get; set; } = [];
    /// <summary>The project's own layers, the lowest first; the last one is its top layer.</summary>
    public List<NotProjectLayer> Layers { get; set; } = [];
}

/// <summary>
/// Another project. From a package (no <see cref="Path"/>): the restored package of id <see cref="Id"/> (see
/// NotGenerator --pack). From a folder: <see cref="Path"/> is its .notproject file, or a folder with only that one (a
/// repository may hold several projects, e.g. modules, each referred to by its file); with <see cref="Git"/> the folder
/// is (in) a git submodule of that repository on <see cref="Branch"/>, e.g. a release branch. Without, it is a project
/// reference: the designer edits that project's layers along with this one's (not the framework's). A project's .user file
/// may put a folder in place of any of them while developing (see <see cref="NotProjectOverrides"/>).
/// </summary>
public class NotProjectReference
{
    /// <summary>The id of the project referred to; the project found must have it. A package is found by it alone.</summary>
    public Guid? Id { get; set; }
    /// <summary>The project's name, for people reading the file; without an id, also what it is known by.</summary>
    public string Name { get; set; } = "";
    /// <summary>
    /// The lowest version of the project this one needs (see <see cref="NotVersion"/>): 1.2.3 takes 1.2.3 up to any
    /// 1.2 fix, never 1.3. Every project that builds on this one needs it then, too: in a version that satisfies all
    /// of them. Without, any version.
    /// </summary>
    public string? Version { get; set; }
    /// <summary>Where the project is; none: from its package.</summary>
    public string? Path { get; set; }
    public string? Git { get; set; }
    public string? Branch { get; set; }
}

/// <summary>The files of one layer; its name, namespace and the layers it depends on are in its model file.</summary>
public class NotProjectLayer
{
    public List<string> Model { get; set; } = [];
    public List<string> Ui { get; set; } = [];
    public List<string> Workflows { get; set; } = [];
    public List<string> Rules { get; set; } = [];
    public List<string> Events { get; set; } = [];
    /// <summary>Known objects: the server creates those that are missing when it starts.</summary>
    public List<string> Knowns { get; set; } = [];
    /// <summary>Settings of module services (see LayerSettings): over those of lower layers, under the configuration's.</summary>
    public List<string> Settings { get; set; } = [];
    /// <summary>Where the designer draws the layer's classes (sheets of its packages); the build does not read them.</summary>
    public List<string> Sheets { get; set; } = [];
    /// <summary>
    /// C# files of the layer, e.g. Logic/**/*.cs with partial classes of its model classes and its &lt;Layer&gt;Layer
    /// class, which registers what the layer brings along (NotLayerBuilder): they are compiled into the model assembly
    /// of every project that builds on the layer (wildcards * and ** allowed).
    /// </summary>
    public List<string> Code { get; set; } = [];
}

/// <summary>
/// A project's .user file (shop.notproject.user, not checked in): projects to take from a folder instead of from where
/// the project file says, e.g. a module one works on while an application uses it.
/// </summary>
public class NotProjectOverrides
{
    public List<NotProjectOverride> Overrides { get; set; } = [];
}

/// <summary>The project <see cref="Id"/> is in <see cref="Path"/> (relative to the .user file).</summary>
public class NotProjectOverride
{
    public Guid Id { get; set; }
    public string Path { get; set; } = "";
}

/// <summary>
/// A layer of a project or of a project it refers to, with full paths and its model. <see cref="Editable"/>: the designer
/// may change it: the project's own, and those of project references (a path without git), also through others.
/// </summary>
public sealed record ResolvedLayer(string Name, string Project, bool Own, IReadOnlyList<LayerDefinition> Definitions, NotProjectLayer Files, bool Editable);

/// <summary>Where a project another one refers to was found.</summary>
public enum ReferenceSource
{
    /// <summary>In the folder the reference names.</summary>
    Folder,
    /// <summary>In the folder the reference names, a git submodule.</summary>
    Git,
    /// <summary>In its restored package.</summary>
    Package,
    /// <summary>In the folder the .user file puts in place of what the reference names.</summary>
    UserFile,
}

/// <summary>
/// A project another one builds on: its file, and the reference that decided on this copy, of the project
/// <see cref="By"/> (its name; the nearest one, if several refer to it).
/// </summary>
public sealed record ResolvedReference(string Path, NotProjectDefinition Definition, string By, NotProjectReference Reference, ReferenceSource Source);

/// <summary>
/// A project with everything it builds on: its top layer and every layer the top layer depends on, in dependency order
/// (the lowest first), so files of a later layer overlay those of an earlier one.
/// </summary>
public sealed class ResolvedProject(string path, NotProjectDefinition definition, string top, IReadOnlyList<ResolvedLayer> layers,
    IReadOnlyDictionary<string, string> projects, IReadOnlyList<ResolvedReference> references)
{
    public string Path { get; } = path;
    public NotProjectDefinition Definition { get; } = definition;
    public string Top { get; } = top;
    public IReadOnlyList<ResolvedLayer> Layers { get; } = layers;
    /// <summary>The project file of every project read, by identity (id, else name): this one and those it builds on.</summary>
    public IReadOnlyDictionary<string, string> Projects { get; } = projects;
    /// <summary>The projects this one builds on, also through others: its own references first, then theirs.</summary>
    public IReadOnlyList<ResolvedReference> References { get; } = references;

    public IEnumerable<string> ModelFiles => Layers.SelectMany(l => l.Files.Model);
    public IEnumerable<string> UiFiles => Layers.SelectMany(l => l.Files.Ui);
    public IEnumerable<string> WorkflowFiles => Layers.SelectMany(l => l.Files.Workflows);
    public IEnumerable<string> RuleFiles => Layers.SelectMany(l => l.Files.Rules);
    public IEnumerable<string> EventFiles => Layers.SelectMany(l => l.Files.Events);
    public IEnumerable<string> KnownFiles => Layers.SelectMany(l => l.Files.Knowns);
    public IEnumerable<string> SettingsFiles => Layers.SelectMany(l => l.Files.Settings);
    /// <summary>The C# files of the layers of other projects; the project's own are compiled by its own model project.</summary>
    public IEnumerable<string> ReferencedCodeFiles => Layers.Where(l => !l.Own).SelectMany(l => l.Files.Code);

    /// <summary>The merged model with its UI: every layer, then UI, workflow, rule, event and known object files in layer order.</summary>
    public MergedModel Merge() => ModelMerger.Merge(Layers.SelectMany(l => l.Definitions), Top,
        UiFiles.Select(LayerLoader.LoadUi).Concat(WorkflowFiles.Select(LayerLoader.LoadWorkflows))
            .Concat(RuleFiles.Select(LayerLoader.LoadRules)).Concat(EventFiles.Select(LayerLoader.LoadEvents))
            .Concat(Layers.SelectMany(l => l.Files.Knowns.Select(f => LayerLoader.LoadKnowns(f, l.Name)))));
}

public static partial class NotProjectLoader
{
    public const string Extension = ".notproject";

    /// <summary>
    /// A language as a project names it: its ISO 639 code. No regions (de-AT): texts are looked up by the language alone.
    /// </summary>
    public const string LanguagePattern = "^[a-z]{2,3}$";

    [GeneratedRegex(LanguagePattern)]
    private static partial Regex LanguageCode();

    private static readonly IDeserializer Deserializer = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();

    private static readonly ISerializer Serializer = new SerializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull | DefaultValuesHandling.OmitEmptyCollections).Build();

    /// <summary>A project file's text for the project, e.g. the one a package holds (comments of the original are not kept).</summary>
    public static string Write(NotProjectDefinition project) => Serializer.Serialize(project);

    public static NotProjectDefinition Parse(string yaml)
    {
        var project = Deserializer.Deserialize<NotProjectDefinition?>(yaml) ?? throw new ModelDefinitionException("The project file is empty.");
        project.Kind ??= NotProjectDefinition.Application;
        if (project.Version != null)
            NotVersion.Parse(project.Version, $"Project '{project.Name}'");
        Require(project.Kind is NotProjectDefinition.Application or NotProjectDefinition.Module,
            $"Project '{project.Name}': kind must be {NotProjectDefinition.Application} or {NotProjectDefinition.Module}, not '{project.Kind}'.");
        foreach (var language in project.Languages)
            Require(LanguageCode().IsMatch(language ?? ""), $"Project '{project.Name}': '{language}' is no language; name it by its code, e.g. en.");
        Require(project.Languages.Distinct().Count() == project.Languages.Count, $"Project '{project.Name}': a language is named twice ({string.Join(", ", project.Languages)}).");
        return project;
    }

    /// <summary>A project file, or the one project file in a folder (a folder that holds several needs the file named).</summary>
    public static string FileIn(string folder)
    {
        if (folder.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) && File.Exists(folder))
            return folder;   // a project file itself, e.g. one of the modules of a repository that holds several
        var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*" + Extension) : [];
        return files.Length == 1 ? files[0]
            : throw new ModelDefinitionException(files.Length == 0
                ? $"'{folder}' holds no {Extension} file{(Directory.Exists(folder) ? "" : " (it does not exist; for a git reference: git submodule update --init)")}."
                : $"'{folder}' holds several projects ({string.Join(", ", files.Select(System.IO.Path.GetFileName))}); name the project file.");
    }

    /// <summary>
    /// Reads the project and the projects it refers to, and orders the layers its top layer needs. <paramref name="packages"/>:
    /// the project files of the restored packages (NotModule items), where references without a path are found; with
    /// <paramref name="fromPackages"/> (a release) also those with a path that give an id and a version, and the .user file
    /// does not count.
    /// </summary>
    public static ResolvedProject Resolve(string path, IEnumerable<string>? packages = null, bool fromPackages = false)
    {
        path = System.IO.Path.GetFullPath(path);
        var definition = Parse(File.ReadAllText(path));
        Require(definition.Layers.Count > 0, $"Project '{path}' has no layers.");
        var all = new Dictionary<string, ResolvedLayer>();
        var modules = Collect(path, definition, all, Packages(packages ?? []), fromPackages ? [] : Overrides(path), fromPackages);
        var top = Layer(path, definition.Layers[^1], own: true, editable: true).Name;

        var order = new List<ResolvedLayer>();
        void Add(string name, HashSet<string> visiting)
        {
            Require(all.TryGetValue(name, out var layer), $"Layer '{name}' is in neither this project nor the projects it refers to.");
            if (order.Contains(layer!)) return;
            Require(visiting.Add(name), $"Layer '{name}' depends on itself.");
            foreach (var dependency in layer!.Definitions.SelectMany(d => d.DependsOn).Distinct())
                Add(dependency, visiting);
            visiting.Remove(name);
            order.Add(layer);
        }
        Add(top, []);
        var projects = modules.ToDictionary(m => m.Key, m => m.Value.Path);
        projects[definition.Identity] = path;
        return new ResolvedProject(path, definition, top, order, projects, [.. modules.Values]);
    }

    /// <summary>The restored packages' projects by id; a package's project always has one.</summary>
    private static Dictionary<Guid, string> Packages(IEnumerable<string> files)
    {
        var packages = new Dictionary<Guid, string>();
        foreach (var file in files.Select(System.IO.Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var project = Parse(File.ReadAllText(file));
            Require(project.Id is { } id && packages.TryAdd(id, file),
                project.Id == null ? $"The package project '{file}' has no id." : $"Two packages hold project '{project.Name}' ({project.Id}): '{packages.GetValueOrDefault(project.Id.Value)}' and '{file}'.");
        }
        return packages;
    }

    /// <summary>The folders the project's .user file puts in place of projects, by id (full paths).</summary>
    private static Dictionary<Guid, string> Overrides(string project)
    {
        var file = project + ".user";
        if (!File.Exists(file))
            return [];
        var overrides = Deserializer.Deserialize<NotProjectOverrides?>(File.ReadAllText(file)) ?? new NotProjectOverrides();
        return overrides.Overrides.ToDictionary(o => o.Id,
            o => System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file)!, o.Path)));
    }

    /// <summary>
    /// The layers of the project and of every project it refers to, also through others. A project is known by its id
    /// (else its name): one that several refer to (an application and its modules all refer to the framework) is read
    /// once, from the nearest reference (the project's own references first, then theirs), so the project decides which
    /// copy. A reference is found in the .user file's folder for its id, else in its path, else among the packages.
    /// </summary>
    private static Dictionary<string, ResolvedReference> Collect(string path, NotProjectDefinition definition, Dictionary<string, ResolvedLayer> all,
        Dictionary<Guid, string> packages, Dictionary<Guid, string> overrides, bool fromPackages)
    {
        var queue = new Queue<(string Path, NotProjectDefinition Definition, bool Own, bool Editable)>([(path, definition, true, true)]);
        var chosen = new Dictionary<string, (string Path, NotProjectDefinition Definition)> { [definition.Identity] = (path, definition) };
        var modules = new Dictionary<string, ResolvedReference>();
        var needed = new List<(string By, string Identity, string Name, NotVersion Version)>();
        while (queue.TryDequeue(out var project))
        {
            foreach (var layer in project.Definition.Layers.Select(l => Layer(project.Path, l, project.Own, project.Editable)))
                Require(all.TryAdd(layer.Name, layer), $"Layer '{layer.Name}' is in project '{layer.Project}' and in '{all.GetValueOrDefault(layer.Name)?.Project}'.");
            foreach (var reference in project.Definition.References)
            {
                string file;
                NotProjectDefinition referenced;
                var source = ReferenceSource.Folder;
                // A project read already (from a nearer reference) is the one; it need not be where this reference says.
                if (reference.Id is { } known && chosen.TryGetValue(known.ToString(), out var read))
                    (file, referenced) = read;
                else
                {
                    (file, var where, source) = Locate(project.Path, project.Definition, reference, packages, overrides, fromPackages);
                    referenced = Parse(File.ReadAllText(file));
                    if (reference.Id != null)
                        Require(referenced.Id == reference.Id, $"Project '{project.Definition.Name}' refers to '{reference.Name}' ({reference.Id}) in '{where}', "
                            + $"but the project there is '{referenced.Name}' ({referenced.Id?.ToString() ?? "no id"}).");
                    else
                        Require(reference.Name == "" || reference.Name == referenced.Name,
                            $"Project '{project.Definition.Name}' refers to '{reference.Name}' in '{where}', but the project there is '{referenced.Name}'.");
                }
                if (reference.Version != null)
                    needed.Add((project.Definition.Name, referenced.Identity, referenced.Name,
                        NotVersion.Parse(reference.Version, $"Project '{project.Definition.Name}', reference '{reference.Name}'")));
                if (!chosen.TryAdd(referenced.Identity, (file, referenced)))
                    continue;
                modules.Add(referenced.Identity, new ResolvedReference(file, referenced, project.Definition.Name, reference, source));
                queue.Enqueue((file, referenced, false, project.Editable && source == ReferenceSource.Folder && referenced.Id != NotProjectDefinition.Framework));
            }
        }
        CheckVersions(chosen, needed);
        return modules;
    }

    /// <summary>The project file a reference means, and where it was found (in words for messages, and as what).</summary>
    private static (string File, string Where, ReferenceSource Source) Locate(string from, NotProjectDefinition by, NotProjectReference reference,
        Dictionary<Guid, string> packages, Dictionary<Guid, string> overrides, bool fromPackages)
    {
        if (reference.Id is { } id && overrides.TryGetValue(id, out var local))
            return (FileIn(local), local, ReferenceSource.UserFile);
        // For a release, a project with an id and a version comes from its package, wherever it is while developing.
        if (reference.Path is { Length: > 0 } relative && !(fromPackages && reference.Id != null && reference.Version != null))
            return (FileIn(System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(from)!, relative))), relative,
                string.IsNullOrEmpty(reference.Git) ? ReferenceSource.Folder : ReferenceSource.Git);
        Require(reference.Id != null, $"Project '{by.Name}' refers to '{reference.Name}' with neither a path nor an id (a package needs its id).");
        Require(packages.TryGetValue(reference.Id!.Value, out var package),
            $"Project '{by.Name}' needs '{reference.Name}' ({reference.Id}), which is no restored package: restore the packages (dotnet restore), "
            + "or give a path to it.");
        return (package!, $"package {reference.Id}", ReferenceSource.Package);
    }

    /// <summary>
    /// Every project in the version all that build on it need: those versions must be of one major and feature version,
    /// and the project read must be of it too, with at least the highest fix needed.
    /// </summary>
    private static void CheckVersions(Dictionary<string, (string Path, NotProjectDefinition Definition)> chosen,
        List<(string By, string Identity, string Name, NotVersion Version)> needed)
    {
        foreach (var group in needed.GroupBy(n => n.Identity))
        {
            var highest = group.MaxBy(n => n.Version);
            var name = highest.Name;
            foreach (var other in group.Where(n => !n.Version.SameFeature(highest.Version)))
                Require(false, $"'{highest.By}' needs {name} {highest.Version} and '{other.By}' needs {name} {other.Version}: "
                    + "two major or feature versions of a project do not go together.");
            var (path, project) = chosen[group.Key];
            Require(NotVersion.TryParse(project.Version, out var actual),
                $"'{highest.By}' needs {name} {highest.Version}, but the project in '{path}' has no version.");
            Require(actual.Satisfies(highest.Version),
                $"'{highest.By}' needs {name} {highest.Version} or a later fix of it, but the project in '{path}' is {actual}.");
        }
    }

    private static ResolvedLayer Layer(string project, NotProjectLayer layer, bool own, bool editable)
    {
        var folder = System.IO.Path.GetDirectoryName(project)!;
        List<string> Full(List<string> files) => [.. files.Select(f => System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, f)))];
        var files = new NotProjectLayer
        {
            Model = Full(layer.Model), Ui = Full(layer.Ui), Workflows = Full(layer.Workflows), Rules = Full(layer.Rules), Events = Full(layer.Events), Knowns = Full(layer.Knowns), Settings = Full(layer.Settings), Sheets = Full(layer.Sheets),
            Code = Code(folder, layer.Code),
        };
        Require(files.Model.Count > 0, $"Project '{project}': a layer has no model file.");
        var definitions = files.Model.Select(LayerLoader.Load).ToList();
        var names = definitions.Select(d => d.Name).Distinct().ToList();
        Require(names.Count == 1 && names[0] != "", $"Project '{project}': the model files of a layer must name the same layer ({string.Join(", ", names)}).");
        return new ResolvedLayer(names[0], project, own, definitions, files, editable);
    }

    /// <summary>The C# files of a layer: its patterns (with * and **) relative to the project's folder, in a fixed order.</summary>
    private static List<string> Code(string folder, List<string> patterns)
    {
        if (patterns.Count == 0)
            return [];
        var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
        matcher.AddIncludePatterns(patterns);
        return [.. matcher.GetResultsInFullPath(folder).Order(StringComparer.Ordinal)];
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ModelDefinitionException(message);
    }
}
