using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Not.Schema;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Not.Designer;

/// <summary>
/// What the designer shows of a project's UI: per entity the UI below the layer's UI file (what it starts from) and what
/// that file sets, both as the files write it (JSON of their YAML), so an edit changes the file and nothing else.
/// </summary>
/// <param name="Version">Of the files a save changes.</param>
/// <param name="File">The layer's UI file the designer edits (relative to the project), null until there is one.</param>
/// <param name="App">Where the project's app runs while developing (its launch settings), if it has one.</param>
/// <param name="Kind">Which of the layer's files: ui, workflows, rules, events or knowns.</param>
/// <param name="Accent">The application's accent colour (of the kind ui only).</param>
/// <param name="Layers">The layers whose files can be edited, the lowest first: the project's own and those of project references.</param>
public sealed record UiView(string Version, string Layer, string? File, IReadOnlyList<string> Languages, IReadOnlyList<UiEntityView> Entities, string? App,
    IReadOnlyList<string> Layers, string Kind = "ui", UiAccentView? Accent = null);

/// <summary>
/// The accent colour: <see cref="Own"/> what the file sets (a colour, or a map from theme to colour; null: nothing),
/// <see cref="Below"/> what the lower layers do, <see cref="Origin"/> the highest of them that sets one.
/// </summary>
public sealed record UiAccentView(JsonNode? Own, JsonNode? Below, string? Origin);

/// <summary>The accent colour as the file shall have it (null: it sets none).</summary>
public sealed record AccentChange(JsonNode? Value);

/// <summary>
/// An entity: <see cref="Below"/> the UI without the edited file, <see cref="Own"/> what the file sets for it (null: nothing),
/// <see cref="Origins"/> per unit (style, texts, features/Name, lists/complete, ...) the highest layer below whose UI file sets it;
/// <see cref="ViewModel"/>: it is one, without lists, lookups, menus, workflows and events; <see cref="Constructors"/>: its
/// constructors with parameters, as the model files declare them; <see cref="CanBeKnown"/>: its objects can be known objects.
/// </summary>
public sealed record UiEntityView(string FullName, string? Layer, IReadOnlyList<UiMember> Members, JsonObject Below, JsonObject? Own,
    IReadOnlyDictionary<string, string> Origins, bool ViewModel, IReadOnlyList<IReadOnlyList<ParameterDefinition>> Constructors, bool CanBeKnown);

/// <summary>A property, reference, collection or custom feature of an entity; type: of a property, or the class referred to.</summary>
public sealed record UiMember(string Name, string Kind, string? Type);

/// <summary>
/// A save: the entities whose part of the UI file changes, as it shall be (null: the file sets nothing for it), and the
/// accent colour if that changes (null: it stays).
/// </summary>
public sealed record UiChange(string Path, string Version, string Layer, Dictionary<string, JsonObject?> Entities, string? Kind = null,
    AccentChange? Accent = null);

/// <summary>
/// A kind of a layer's files the designer edits per entity: the UI, or its workflows, rules, events or known objects (each in files
/// of their own, laid out like UI files). <see cref="Section"/>: the one section of an entity such files hold (null: the UI's).
/// </summary>
internal sealed record FileKind(string Key, string Extension, Func<NotProjectLayer, List<string>> Files, Func<string, UiDefinition> Parse,
    string? Section, string[] Before);

public static partial class UiDesign
{
    private static readonly FileKind[] Kinds =
    [
        new("ui", ".ui.yaml", f => f.Ui, LayerLoader.ParseUi, null, ["workflows", "rules", "events", "knowns", "sheets", "code"]),
        new("workflows", ".workflows.yaml", f => f.Workflows, LayerLoader.ParseWorkflows, "workflows", ["rules", "events", "knowns", "sheets", "code"]),
        new("rules", ".rules.yaml", f => f.Rules, LayerLoader.ParseRules, "rules", ["events", "knowns", "sheets", "code"]),
        new("events", ".events.yaml", f => f.Events, LayerLoader.ParseEvents, "events", ["knowns", "sheets", "code"]),
        new("knowns", ".knowns.yaml", f => f.Knowns, text => LayerLoader.ParseKnowns(text), "knowns", ["sheets", "code"]),
    ];

    private static FileKind KindOf(string? key) => Kinds.FirstOrDefault(k => k.Key == (key ?? "ui")) ?? throw new ArgumentException($"There are no '{key}' files.");

    /// <summary>The identity of a list's entries: workflows, rules, events and known objects by name, as the merger matches them.</summary>
    private static string? Identity(string list, JsonObject item) => UiIdentity.Of(list, item);

    private static readonly ISerializer Serializer = new SerializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull | DefaultValuesHandling.OmitEmptyCollections | DefaultValuesHandling.OmitDefaults).Build();

    private static ResolvedProject Resolve(string path)
    {
        var file = NotProjectLoader.FileIn(path);
        return NotProjectLoader.Resolve(file, ModuleCatalog.Restored(file));
    }

    /// <summary>The top layer, or the editable one named.</summary>
    private static ResolvedLayer LayerOf(ResolvedProject project, string? name)
        => project.Layers.LastOrDefault(l => l.Editable && (name == null || l.Name == name)) ?? throw new ArgumentException($"The project has no layer '{name}' to edit.");

    private static string Version(ResolvedLayer layer, FileKind kind)
    {
        var files = kind.Files(layer.Files).Prepend(layer.Project);
        var text = string.Join("\0", files.Select(f => f + "\0" + (File.Exists(f) ? File.ReadAllText(f) : "")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    /// <summary>The files of a kind of every layer, in their order.</summary>
    private static IEnumerable<string> FilesOf(ResolvedProject project, FileKind kind) => project.Layers.SelectMany(l => kind.Files(l.Files));

    /// <summary>The merged UI with the edited file as given: the UI files, then the workflow, rule, event and known object files.</summary>
    private static UiDefinition Merge(ResolvedProject project, string edited, string text)
        => ModelMerger.Merge(project.Layers.SelectMany(l => l.Definitions), project.Top,
            Kinds.SelectMany(k => FilesOf(project, k).Select(f => k.Parse(f == edited ? text : File.ReadAllText(f))))).Ui;

    public static UiView Load(string path, string? layerName = null, string? kindKey = null)
    {
        var project = Resolve(path);
        var layer = LayerOf(project, layerName);
        var kind = KindOf(kindKey);
        var edited = kind.Files(layer.Files).FirstOrDefault();
        // Below is the lower layers alone: the layer's other files add nothing to the kind's section, but may refer to
        // the edited file (a UI command to its workflow), which would not merge without it.
        var below = BelowUi(project, layer);
        var file = edited != null && File.Exists(edited) ? YamlTree.Parse(File.ReadAllText(edited)) : [];
        var own = EntitiesIn(file);
        var model = project.Merge();
        var classes = model.Classes.ToDictionary(c => c.FullName);
        var viewModels = model.ViewModels.ToDictionary(v => v.FullName);
        var origins = Origins(project, layer, kind, edited);
        string? DeclaredIn(string entity) => classes.GetValueOrDefault(entity)?.Layer ?? viewModels.GetValueOrDefault(entity)?.Layer;
        // The layer does not know the entities of those above it.
        var above = project.Layers.SkipWhile(l => l.Name != layer.Name).Skip(1).Select(l => l.Name).ToHashSet();
        var entities = below.AllEntities().Where(e => own.ContainsKey(e.FullName) || DeclaredIn(e.FullName) is not { } l || !above.Contains(l))
            .OrderBy(e => e.FullName, StringComparer.Ordinal).Select(e =>
        {
            var json = Json(e, kind);
            return new UiEntityView(e.FullName, DeclaredIn(e.FullName), Members(model, e, classes), json, own.GetValueOrDefault(e.FullName),
                origins.GetValueOrDefault(e.FullName) ?? [], viewModels.ContainsKey(e.FullName),
                [.. viewModels.GetValueOrDefault(e.FullName)?.Definition.Constructors.Select(c => c.Parameters).Where(p => p.Count > 0) ?? []], KnownMerger.CanBeKnown(e.FullName, classes));
        }).ToList();
        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var e in entities)
            Cultures(e.Below, used);
        foreach (var o in own.Values)
            Cultures(o, used);
        // The invariant texts, the project's other languages in its order, then those only the texts have.
        var languages = project.Definition.Languages.Skip(1).Prepend("").Union(used);
        var folder = System.IO.Path.GetDirectoryName(project.Path)!;
        return new UiView(Version(layer, kind), layer.Name, edited == null ? null : System.IO.Path.GetRelativePath(folder, edited).Replace('\\', '/'),
            [.. languages], entities, AppUrl(folder), [.. project.Layers.Where(l => l.Editable).Select(l => l.Name)], kind.Key,
            kind.Section != null ? null : Accent(project, layer, below));
    }

    /// <summary>The merged UI of the layers below one.</summary>
    private static UiDefinition BelowUi(ResolvedProject project, ResolvedLayer layer)
    {
        var lower = project.Layers.TakeWhile(l => l.Name != layer.Name).ToList();
        return ModelMerger.Merge(project.Layers.SelectMany(l => l.Definitions), project.Top,
            Kinds.SelectMany(k => lower.SelectMany(l => k.Files(l.Files)).Select(f => k.Parse(File.ReadAllText(f))))).Ui;
    }

    private static UiAccentView Accent(ResolvedProject project, ResolvedLayer layer, UiDefinition below)
    {
        var edited = Kinds[0].Files(layer.Files).FirstOrDefault();
        var own = edited != null && File.Exists(edited) ? YamlTree.Parse(File.ReadAllText(edited))[AccentKey] : null;
        return new UiAccentView(own?.DeepClone(), JsonSerializer.SerializeToNode(below.Accent), AccentOrigin(project, layer, Kinds[0], edited));
    }

    /// <summary>The accent colour as the project's top layer has it.</summary>
    internal static UiAccentView Accent(ResolvedProject project)
    {
        var top = project.Layers.First(l => l.Name == project.Top);
        return Accent(project, top, BelowUi(project, top));
    }

    /// <summary>Sets the top layer's accent colours of the themes given ("": every theme; a colour "": none); those of other themes stay.</summary>
    internal static void SetAccent(string path, IReadOnlyDictionary<string, string> changes, IProjectStore store)
    {
        var view = Load(path);
        var own = view.Accent!.Own as JsonObject ?? (view.Accent.Own is { } color ? new JsonObject { [""] = color.DeepClone() } : []);
        var colors = new JsonObject();
        // The colour for every theme first.
        foreach (var theme in own.Select(o => o.Key).Union(changes.Keys).OrderBy(t => t != ""))
            if ((changes.TryGetValue(theme, out var changed) ? changed?.Trim() : own[theme]?.GetValue<string>()) is { Length: > 0 } value)
                colors[theme] = value;
        var accent = colors.Count == 0 ? null : colors.Count == 1 && colors[""] is { } every ? every.DeepClone() : colors;
        Save(new UiChange(path, view.Version, view.Layer, [], Accent: new AccentChange(accent)), store);
    }

    private const string AccentKey = "accent";

    /// <summary>The files of the kind below the edited one, in their order, each with its layer.</summary>
    private static IEnumerable<(string File, string Layer)> Below(ResolvedProject project, ResolvedLayer layer, FileKind kind, string? edited)
    {
        var files = project.Layers.SelectMany(l => kind.Files(l.Files).Select(f => (File: f, Layer: l.Name)));
        return edited == null ? files.Where(f => f.Layer != layer.Name) : files.TakeWhile(f => f.File != edited);
    }

    /// <summary>The highest layer below the edited file that sets the accent colour.</summary>
    private static string? AccentOrigin(ResolvedProject project, ResolvedLayer layer, FileKind kind, string? edited)
        => Below(project, layer, kind, edited).LastOrDefault(f => YamlTree.Parse(File.ReadAllText(f.File))[AccentKey] != null).Layer;

    /// <summary>The address of the project's web app: the first applicationUrl of a launch settings file next to the project file.</summary>
    internal static string? AppUrl(string folder)
    {
        foreach (var settings in Directory.EnumerateDirectories(folder).Select(d => System.IO.Path.Combine(d, "Properties", "launchSettings.json")).Where(File.Exists))
            if (JsonNode.Parse(File.ReadAllText(settings))?["profiles"] is JsonObject profiles)
                foreach (var (_, profile) in profiles)
                    if (profile?["applicationUrl"]?.GetValue<string>() is { } urls)
                        return urls.Split(';')[0];
        return null;
    }

    /// <summary>The sections whose items are each a unit of an override; an entity's style and texts are units of their own.</summary>
    private static readonly string[] Named = ["features", "lists", "forms", "lookups", "menus", "customFeatures"];

    /// <summary>
    /// The units an entity's part of a file sets: style, texts, features/Name, lists/complete, ...; in a workflow, rule
    /// or event file its entries (rules/unique:Code, workflows/Custom:approve).
    /// </summary>
    private static IEnumerable<string> Units(JsonObject entity, FileKind kind)
    {
        if (kind.Section is { } list)
        {
            // Nobody overrides a known object: one of the same key is the same object, which the lower layer creates.
            if (list == "knowns")
                yield break;
            if (entity[list] is JsonArray entries)
                foreach (var entry in entries.OfType<JsonObject>())
                    if (Identity(list, entry) is { } id)
                        yield return $"{list}/{id}";
            yield break;
        }
        foreach (var whole in new[] { "style", "texts" })
            if (entity[whole] is JsonObject { Count: > 0 })
                yield return whole;
        foreach (var section in Named)
            if (entity[section] is JsonObject items)
                foreach (var (name, _) in items)
                    yield return $"{section}/{name}";
    }

    /// <summary>Per entity and unit, the highest layer whose file of the kind sets it, of the files below the edited one.</summary>
    private static Dictionary<string, Dictionary<string, string>> Origins(ResolvedProject project, ResolvedLayer layer, FileKind kind, string? edited)
    {
        var result = new Dictionary<string, Dictionary<string, string>>();
        foreach (var (file, name) in Below(project, layer, kind, edited))
            foreach (var (full, entity) in EntitiesIn(YamlTree.Parse(File.ReadAllText(file))))
                foreach (var unit in Units(entity, kind))
                    (result.TryGetValue(full, out var units) ? units : result[full] = [])[unit] = name;
        return result;
    }

    /// <summary>The entities of a UI file by full name: those of its packages and those it names in full.</summary>
    private static Dictionary<string, JsonObject> EntitiesIn(JsonObject file)
    {
        var result = new Dictionary<string, JsonObject>();
        if (file["packages"] is JsonObject packages)
            foreach (var (ns, package) in packages)
                if (package?["entities"] is JsonObject entities)
                    foreach (var (name, entity) in entities)
                        if (entity is JsonObject e)
                            result[$"{ns}.{name}"] = e;
        if (file["entities"] is JsonObject named)
            foreach (var (full, entity) in named)
                if (entity is JsonObject e)
                    result[full] = e;
        return result;
    }

    /// <summary>
    /// An entity's merged UI as a file of the kind would write it: for the UI without its workflows, rules, events and known objects,
    /// columns with their styles; for one of their files only that section, the texts too (rules name them).
    /// </summary>
    private static JsonObject Json(UiEntityDefinition entity, FileKind kind)
    {
        var json = YamlTree.Parse(Serializer.Serialize(entity));
        if (kind.Section is { } section)
        {
            foreach (var key in json.Select(p => p.Key).Where(k => k != section && k != "texts").ToList())
                json.Remove(key);
            return json;
        }
        foreach (var gone in UiIdentity.Lists)
            json.Remove(gone);
        if (json["lists"] is JsonObject lists)
            foreach (var (_, list) in lists)
                if (list is JsonObject l && l["columnStyles"] is JsonObject styles)
                {
                    l.Remove("columnStyles");
                    if (l["columns"] is JsonArray columns)
                        l["columns"] = new JsonArray([.. columns.Select(c => c?.GetValue<string>() is { } name && styles[name] is JsonNode style
                            ? new JsonObject { ["name"] = name, ["style"] = style.DeepClone() } : c?.DeepClone())]);
                }
        return json;
    }

    /// <summary>The cultures of texts anywhere in a value: of text styles (title: { "": ..., de: ... }) and of an entity's texts, but not of references ({ ref: ... }).</summary>
    private static void Cultures(JsonNode? node, ISet<string> cultures)
    {
        void Of(JsonNode? text)
        {
            if (text is JsonObject byCulture)
                foreach (var (culture, value) in byCulture)
                    if (value is JsonValue && culture != "ref") cultures.Add(culture);
        }
        if (node is JsonObject o)
            foreach (var (key, value) in o)
            {
                if (UiStyles.TextKeys.Contains(key))
                    Of(value);
                else if (key == "texts" && value is JsonObject texts)
                    foreach (var (_, text) in texts)
                        Of(text);
                else
                    Cultures(value, cultures);
            }
        else if (node is JsonArray a)
            foreach (var item in a)
                Cultures(item, cultures);
    }

    private static IReadOnlyList<UiMember> Members(MergedModel model, UiEntityDefinition entity, Dictionary<string, ModelClass> classes)
    {
        var result = new List<UiMember>();
        for (var c = classes.GetValueOrDefault(entity.FullName); c != null; c = c.Base == null ? null : classes[c.Base])
        {
            result.AddRange(c.Properties.Select(p => new UiMember(p.Definition.Name, "property", p.Definition.Type.ToString())));
            foreach (var a in model.Associations)
                foreach (var (mine, other) in new[] { (a.Source, a.Target), (a.Target, a.Source) })
                    if (mine.Class == c.FullName && mine.Property != "")
                        result.Add(new UiMember(mine.Property, mine.Multiplicity == Multiplicity.Many ? "collection" : "reference", other.Class));
        }
        if (model.ViewModels.FirstOrDefault(v => v.FullName == entity.FullName) is { } viewModel)
        {
            result.AddRange(viewModel.Definition.Properties.Select(p => new UiMember(p.Name, "property", p.Type.ToString())));
            result.AddRange(viewModel.Definition.References.Select(r => new UiMember(r.Name, "reference", viewModel.ReferenceTargets[r.Name])));
        }
        result.AddRange(entity.CustomFeatures.Select(f => new UiMember(f.Key, "custom", f.Value.DataType)));
        return [.. result.DistinctBy(m => m.Name)];
    }

    // ── Saving ────────────────────────────────────────────────────────────────

    public static (UiView View, IReadOnlyList<string> Written) Save(UiChange change, IProjectStore store)
    {
        var project = Resolve(change.Path);
        var layer = LayerOf(project, change.Layer);
        var kind = KindOf(change.Kind);
        if (Version(layer, kind) != change.Version)
            throw new InvalidOperationException("The project's files have changed since they were opened: open them again (the unsaved changes are lost).");
        var files = new Dictionary<string, string>();
        var file = kind.Files(layer.Files).FirstOrDefault() ?? ModelDesign.NewLayerFile(layer, kind.Key, kind.Extension, kind.Before, files);
        var old = File.Exists(file) ? File.ReadAllText(file) : null;
        var origins = Origins(project, layer, kind, file);
        if (change.Accent != null && kind.Section != null)
            throw new ArgumentException("The accent belongs in a UI file.");
        var text = Write(old, layer.Name, change.Entities, full => origins.GetValueOrDefault(full), kind, change.Accent,
            kind.Section == null ? AccentOrigin(project, layer, kind, file) : null);

        // The check: the whole model with the file as it would be (a new file too: before, a new UI file was not checked at all).
        MergeWith(project, kind, layer, file, text);
        ModelDesign.CheckAlone([layer], alone => MergeWith(alone, kind, layer, file, text));

        if (text != old)
            files[file] = text;
        store.Write(files);
        var folder = System.IO.Path.GetDirectoryName(project.Path)!;
        return (Load(project.Path, layer.Name, kind.Key), [.. files.Keys.Select(f => System.IO.Path.GetRelativePath(folder, f).Replace('\\', '/'))]);
    }

    /// <summary>The check of a save: the merged model with the file as it would be, also a new one the project lists only after the save.</summary>
    private static void MergeWith(ResolvedProject project, FileKind kind, ResolvedLayer layer, string file, string text)
    {
        if (kind.Files(layer.Files).Contains(file))
            Merge(project, file, text);
        else
            ModelMerger.Merge(project.Layers.SelectMany(l => l.Definitions), project.Top,
                Kinds.SelectMany(k => FilesOf(project, k).Select(f => k.Parse(File.ReadAllText(f)))).Append(kind.Parse(text)));
    }

    /// <summary>The file's text with the entities as given: each where the file has it (in its package, or named in full), new ones in their package.</summary>
    internal static string Write(string? old, string layer, IReadOnlyDictionary<string, JsonObject?> entities,
        Func<string, IReadOnlyDictionary<string, string>?>? origins = null, FileKind? kind = null, AccentChange? accent = null, string? accentOrigin = null)
    {
        kind ??= Kinds[0];
        YamlText? yaml = null;
        if (old != null)
            try { yaml = new YamlText(old); }
            catch (InvalidOperationException) { /* comments only: no mapping yet */ }
        if (yaml == null)
        {
            var packages = new JsonObject();
            foreach (var (full, entity) in entities.Where(e => e.Value is { Count: > 0 }))
            {
                var (ns, name) = Split(full);
                var package = (JsonObject)(packages[ns] ??= new JsonObject { ["entities"] = new JsonObject() });
                ((JsonObject)package["entities"]!)[name] = entity!.DeepClone();
            }
            if (packages.Count == 0 && accent?.Value == null)
                return old ?? "";
            var head = old?.TrimEnd() is { Length: > 0 } comments ? comments + "\n" : Header(kind, layer);
            yaml = new YamlText(head + YamlTree.Block(new JsonObject { ["packages"] = packages }, Identity));
        }
        else
            foreach (var (full, entity) in entities)
                Put(yaml, full, entity is { Count: > 0 } ? (JsonObject)entity.DeepClone() : null);
        if (accent != null)
        {
            // A file that only had the accent keeps a key: an empty mapping is no UI file.
            if (accent.Value == null && yaml.Root.Children.Count == 1 && YamlText.Get(yaml.Root, AccentKey) != null)
                yaml.Set(r => r, "packages", "{}");
            // It is about the whole file: a new one goes on top.
            if (accent.Value is { } color && YamlText.Get(yaml.Root, AccentKey) == null)
                yaml.Prepend(r => r, AccentKey, YamlTree.Render(color, AccentKey));
            else
                YamlTree.Apply(yaml, r => r, AccentKey, accent.Value?.DeepClone());
        }
        if (origins != null)
            Markers(yaml, origins, kind, accentOrigin);
        return yaml.Result;
    }

    /// <summary>The first comment of a new file.</summary>
    private static string Header(FileKind kind, string layer) => kind.Key switch
    {
        "workflows" => $"# The workflows of the {layer} layer: steps the server runs when a command starts them.\n",
        "rules" => $"# The rules of the {layer} layer: what objects of its entities must keep.\n",
        "events" => $"# The events of the {layer} layer: steps the server runs when objects are created, saved or deleted.\n",
        "knowns" => $"# The known objects of the {layer} layer: the server creates those that are missing when it starts.\n",
        _ => $"# The UI of the {layer} layer: how its entities are shown.\n",
    };

    [System.Text.RegularExpressions.GeneratedRegex(@"^#\s*(BEGIN|END) Override\b")]
    private static partial System.Text.RegularExpressions.Regex Marker();

    /// <summary>
    /// "# BEGIN Override of Security" and "# END Override of Security" around each unit the file sets that a layer below
    /// sets too (the highest one named), anew on every save: markers of what no longer overrides go.
    /// </summary>
    private static void Markers(YamlText yaml, Func<string, IReadOnlyDictionary<string, string>?> origins, FileKind kind, string? accentOrigin)
    {
        yaml.RemoveComments(Marker());
        if (accentOrigin != null && YamlText.Get(yaml.Root, AccentKey) != null && !YamlText.IsFlow(yaml.Root))
            yaml.Wrap(r => r, AccentKey, $"BEGIN Override of {accentOrigin}", $"END Override of {accentOrigin}");
        static YamlText.At At(IReadOnlyList<string> path) => root => path.Aggregate(root, (map, key) => (YamlMappingNode)YamlText.Get(map, key)!);
        var wrapped = new Dictionary<string, (List<string> Path, SortedSet<string> Layers)>();
        var entries = new List<(List<string> Entity, string Section, string Id, string Layer)>();
        foreach (var (full, entity) in EntitiesIn(YamlTree.Parse(yaml.Result)))
        {
            if (origins(full) is not { Count: > 0 } units)
                continue;
            var (ns, name) = Split(full);
            List<string> where = YamlText.Get(yaml.Root, "entities") is YamlMappingNode named && YamlText.Get(named, full) != null
                ? ["entities", full] : ["packages", ns, "entities", name];
            foreach (var unit in Units(entity, kind))
            {
                if (!units.TryGetValue(unit, out var layer))
                    continue;
                // An entry of a workflow, rule or event list: the comments go around the entry, if the list is in block style.
                if (kind.Section is { } section && At(where)(yaml.Root) is var entityMap
                    && YamlText.Get(entityMap, section) is YamlSequenceNode list && !YamlText.IsFlow(list))
                {
                    entries.Add((where, section, unit[(section.Length + 1)..], layer));
                    continue;
                }
                // The comments go around the unit's key, or around the nearest key above it that is not inside a { } mapping.
                var path = where.Concat(unit.Split('/')).ToList();
                var keep = 1;
                var map = yaml.Root;
                for (var i = 0; i < path.Count; i++)
                {
                    if (!YamlText.IsFlow(map))
                        keep = i + 1;
                    if (YamlText.Get(map, path[i]) is not YamlMappingNode next)
                        break;
                    map = next;
                }
                var target = path.Take(keep).ToList();
                var key = string.Join('\0', target);
                if (!wrapped.TryGetValue(key, out var entry))
                    wrapped[key] = entry = (target, new SortedSet<string>(StringComparer.Ordinal));
                entry.Layers.Add(layer);
            }
        }
        foreach (var (path, layers) in wrapped.Values)
        {
            var of = string.Join(", ", layers);
            yaml.Wrap(At(path[..^1]), path[^1], $"BEGIN Override of {of}", $"END Override of {of}");
        }
        // Entries of a list from the last to the first (see WrapItem).
        int IndexOf((List<string> Entity, string Section, string Id, string Layer) e)
            => YamlText.Items(At(e.Entity)(yaml.Root), e.Section).Select(i => Identity(e.Section, (JsonObject)YamlTree.ToJson(i)!)).ToList().IndexOf(e.Id);
        foreach (var e in entries.OrderByDescending(IndexOf).ToList())
            yaml.WrapItem(At(e.Entity), e.Section, IndexOf(e), $"BEGIN Override of {e.Layer}", $"END Override of {e.Layer}");
    }

    internal static (string Ns, string Name) Split(string full)
    {
        var dot = full.LastIndexOf('.');
        if (dot <= 0)
            throw new ArgumentException($"'{full}' is no full name (Namespace.Name).");
        return (full[..dot], full[(dot + 1)..]);
    }

    /// <summary>An entity's part of the file as given, or none.</summary>
    internal static void Put(YamlText yaml, string full, JsonObject? entity)
    {
        var (ns, name) = Split(full);
        static YamlMappingNode? Map(YamlNode? node) => node as YamlMappingNode;
        YamlMappingNode Root(YamlMappingNode r) => r;
        YamlMappingNode Packages(YamlMappingNode r) => Map(YamlText.Get(r, "packages"))!;
        YamlMappingNode Package(YamlMappingNode r) => Map(YamlText.Get(Packages(r), ns))!;
        YamlMappingNode Entities(YamlMappingNode r) => Map(YamlText.Get(Package(r), "entities"))!;
        YamlMappingNode Named(YamlMappingNode r) => Map(YamlText.Get(r, "entities"))!;

        // Named in full, outside the packages.
        if (Map(YamlText.Get(yaml.Root, "entities")) is { } named && YamlText.Get(named, full) != null)
        {
            if (entity == null && named.Children.Count == 1)
                yaml.Set(Root, "entities", null);
            else
                YamlTree.Apply(yaml, Named, full, entity, Identity);
            return;
        }
        var packages = Map(YamlText.Get(yaml.Root, "packages"));
        var package = packages == null ? null : Map(YamlText.Get(packages, ns));
        var entities = package == null ? null : Map(YamlText.Get(package, "entities"));
        if (entities != null && YamlText.Get(entities, name) != null)
        {
            if (entity != null || entities.Children.Count > 1)
                YamlTree.Apply(yaml, Entities, name, entity, Identity);
            else if (package!.Children.Count > 1)
                yaml.Set(Package, "entities", null);
            else if (packages!.Children.Count > 1)
                yaml.Set(Packages, ns, null);
            else
                yaml.Set(Root, "packages", "{}");
            return;
        }
        if (entity == null)
            return;
        if (packages is not { Children.Count: > 0 })
            YamlTree.Apply(yaml, Root, "packages", new JsonObject { [ns] = new JsonObject { ["entities"] = new JsonObject { [name] = entity } } }, "entities");
        else if (package is not { Children.Count: > 0 })
            YamlTree.Apply(yaml, Packages, ns, new JsonObject { ["entities"] = new JsonObject { [name] = entity } });
        else if (entities is not { Children.Count: > 0 })
            YamlTree.Apply(yaml, Package, "entities", new JsonObject { [name] = entity });
        else
            YamlTree.Apply(yaml, Entities, name, entity, Identity);
    }
}
