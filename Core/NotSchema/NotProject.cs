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
    /// <summary>Projects whose layers this one may build on, e.g. the framework.</summary>
    public List<NotProjectReference> References { get; set; } = [];
    /// <summary>The project's own layers, the lowest first; the last one is its top layer.</summary>
    public List<NotProjectLayer> Layers { get; set; } = [];
}

/// <summary>
/// Another project, in <see cref="Path"/>: its .notproject file, or a folder with only that one (a repository may hold several
/// projects, e.g. modules, each referred to by its file). With <see cref="Git"/> the folder is (in) a git
/// submodule of that repository on <see cref="Branch"/>, e.g. a release branch; without, a folder that is there.
/// </summary>
public class NotProjectReference
{
    /// <summary>The id of the project referred to; the project in <see cref="Path"/> must have it.</summary>
    public Guid? Id { get; set; }
    /// <summary>The project's name, for people reading the file; without an id, also what it is known by.</summary>
    public string Name { get; set; } = "";
    /// <summary>
    /// The lowest version of the project this one needs (see <see cref="NotVersion"/>): 1.2.3 takes 1.2.3 up to any
    /// 1.2 fix, never 1.3. Every project that builds on this one needs it then, too: in a version that satisfies all
    /// of them. Without, any version.
    /// </summary>
    public string? Version { get; set; }
    public string Path { get; set; } = "";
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
}

/// <summary>A layer of a project or of a project it refers to, with full paths and its model.</summary>
public sealed record ResolvedLayer(string Name, string Project, bool Own, IReadOnlyList<LayerDefinition> Definitions, NotProjectLayer Files);

/// <summary>
/// A project with everything it builds on: its top layer and every layer the top layer depends on, in dependency order
/// (the lowest first), so files of a later layer overlay those of an earlier one.
/// </summary>
public sealed class ResolvedProject(string path, NotProjectDefinition definition, string top, IReadOnlyList<ResolvedLayer> layers)
{
    public string Path { get; } = path;
    public NotProjectDefinition Definition { get; } = definition;
    public string Top { get; } = top;
    public IReadOnlyList<ResolvedLayer> Layers { get; } = layers;

    public IEnumerable<string> ModelFiles => Layers.SelectMany(l => l.Files.Model);
    public IEnumerable<string> UiFiles => Layers.SelectMany(l => l.Files.Ui);
    public IEnumerable<string> WorkflowFiles => Layers.SelectMany(l => l.Files.Workflows);
    public IEnumerable<string> RuleFiles => Layers.SelectMany(l => l.Files.Rules);
    public IEnumerable<string> EventFiles => Layers.SelectMany(l => l.Files.Events);

    /// <summary>The merged model with its UI: every layer, then UI, workflow, rule and event files in layer order.</summary>
    public MergedModel Merge() => ModelMerger.Merge(Layers.SelectMany(l => l.Definitions), Top,
        UiFiles.Select(LayerLoader.LoadUi).Concat(WorkflowFiles.Select(LayerLoader.LoadWorkflows))
            .Concat(RuleFiles.Select(LayerLoader.LoadRules)).Concat(EventFiles.Select(LayerLoader.LoadEvents)));
}

public static class NotProjectLoader
{
    public const string Extension = ".notproject";

    private static readonly IDeserializer Deserializer = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();

    public static NotProjectDefinition Parse(string yaml)
    {
        var project = Deserializer.Deserialize<NotProjectDefinition?>(yaml) ?? throw new ModelDefinitionException("The project file is empty.");
        project.Kind ??= NotProjectDefinition.Application;
        if (project.Version != null)
            NotVersion.Parse(project.Version, $"Project '{project.Name}'");
        Require(project.Kind is NotProjectDefinition.Application or NotProjectDefinition.Module,
            $"Project '{project.Name}': kind must be {NotProjectDefinition.Application} or {NotProjectDefinition.Module}, not '{project.Kind}'.");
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

    /// <summary>Reads the project and the projects it refers to, and orders the layers its top layer needs.</summary>
    public static ResolvedProject Resolve(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        var definition = Parse(File.ReadAllText(path));
        Require(definition.Layers.Count > 0, $"Project '{path}' has no layers.");
        var all = new Dictionary<string, ResolvedLayer>();
        Collect(path, definition, own: true, all, []);
        var top = Layer(path, definition.Layers[^1], own: true).Name;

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
        return new ResolvedProject(path, definition, top, order);
    }

    /// <summary>
    /// The layers of the project and of every project it refers to, also through others. A project is known by its id
    /// (else its name): one that several refer to (an application and its modules all refer to the framework) is read
    /// once, from the nearest reference (the project's own references first, then theirs), so the project decides which copy.
    /// </summary>
    private static void Collect(string path, NotProjectDefinition definition, bool own, Dictionary<string, ResolvedLayer> all, HashSet<string> seen)
    {
        var queue = new Queue<(string Path, NotProjectDefinition Definition, bool Own)>([(path, definition, own)]);
        var chosen = new Dictionary<string, (string Path, NotProjectDefinition Definition)> { [definition.Identity] = (path, definition) };
        var needed = new List<(string By, string Identity, string Name, NotVersion Version)>();
        seen.Add(definition.Identity);
        while (queue.TryDequeue(out var project))
        {
            foreach (var layer in project.Definition.Layers.Select(l => Layer(project.Path, l, project.Own)))
                Require(all.TryAdd(layer.Name, layer), $"Layer '{layer.Name}' is in project '{layer.Project}' and in '{all.GetValueOrDefault(layer.Name)?.Project}'.");
            foreach (var reference in project.Definition.References)
            {
                var file = FileIn(System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(project.Path)!, reference.Path)));
                var referenced = Parse(File.ReadAllText(file));
                if (reference.Id != null)
                    Require(referenced.Id == reference.Id, $"Project '{project.Definition.Name}' refers to '{reference.Name}' ({reference.Id}) in '{reference.Path}', "
                        + $"but the project there is '{referenced.Name}' ({referenced.Id?.ToString() ?? "no id"}).");
                else
                    Require(reference.Name == "" || reference.Name == referenced.Name,
                        $"Project '{project.Definition.Name}' refers to '{reference.Name}' in '{reference.Path}', but the project there is '{referenced.Name}'.");
                if (reference.Version != null)
                    needed.Add((project.Definition.Name, referenced.Identity, referenced.Name,
                        NotVersion.Parse(reference.Version, $"Project '{project.Definition.Name}', reference '{reference.Name}'")));
                if (!seen.Add(referenced.Identity))
                    continue;
                chosen[referenced.Identity] = (file, referenced);
                queue.Enqueue((file, referenced, false));
            }
        }
        CheckVersions(chosen, needed);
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

    private static ResolvedLayer Layer(string project, NotProjectLayer layer, bool own)
    {
        var folder = System.IO.Path.GetDirectoryName(project)!;
        List<string> Full(List<string> files) => [.. files.Select(f => System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, f)))];
        var files = new NotProjectLayer
        {
            Model = Full(layer.Model), Ui = Full(layer.Ui), Workflows = Full(layer.Workflows), Rules = Full(layer.Rules), Events = Full(layer.Events),
        };
        Require(files.Model.Count > 0, $"Project '{project}': a layer has no model file.");
        var definitions = files.Model.Select(LayerLoader.Load).ToList();
        var names = definitions.Select(d => d.Name).Distinct().ToList();
        Require(names.Count == 1 && names[0] != "", $"Project '{project}': the model files of a layer must name the same layer ({string.Join(", ", names)}).");
        return new ResolvedLayer(names[0], project, own, definitions, files);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ModelDefinitionException(message);
    }
}
