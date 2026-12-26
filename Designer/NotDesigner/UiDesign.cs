using System.Security.Cryptography;
using System.Text;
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
public sealed record UiView(string Version, string Layer, string? File, IReadOnlyList<string> Languages, IReadOnlyList<UiEntityView> Entities, string? App);

/// <summary>
/// An entity: <see cref="Below"/> the UI without the edited file, <see cref="Own"/> what the file sets for it (null: nothing),
/// <see cref="Origins"/> per unit (style, texts, features/Name, lists/complete, ...) the highest layer below whose UI file sets it.
/// </summary>
public sealed record UiEntityView(string FullName, string? Layer, IReadOnlyList<UiMember> Members, JsonObject Below, JsonObject? Own,
    IReadOnlyDictionary<string, string> Origins);

/// <summary>A property, reference, collection or custom feature of an entity; type: of a property, or the class referred to.</summary>
public sealed record UiMember(string Name, string Kind, string? Type);

/// <summary>A save: the entities whose part of the UI file changes, as it shall be (null: the file sets nothing for it).</summary>
public sealed record UiChange(string Path, string Version, string Layer, Dictionary<string, JsonObject?> Entities);

public static partial class UiDesign
{
    private static readonly ISerializer Serializer = new SerializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull | DefaultValuesHandling.OmitEmptyCollections | DefaultValuesHandling.OmitDefaults).Build();

    private static ResolvedProject Resolve(string path)
    {
        var file = NotProjectLoader.FileIn(path);
        return NotProjectLoader.Resolve(file, ModuleCatalog.Restored(file));
    }

    /// <summary>The top own layer, or the one named.</summary>
    private static ResolvedLayer LayerOf(ResolvedProject project, string? name)
        => project.Layers.LastOrDefault(l => l.Own && (name == null || l.Name == name)) ?? throw new ArgumentException($"The project has no own layer '{name}'.");

    private static string Version(ResolvedProject project, ResolvedLayer layer)
    {
        var files = layer.Files.Ui.Prepend(project.Path);
        var text = string.Join("\0", files.Select(f => f + "\0" + (File.Exists(f) ? File.ReadAllText(f) : "")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    /// <summary>The merged UI with the edited file as given (null: without it).</summary>
    private static UiDefinition Merge(ResolvedProject project, string? edited, string? text)
        => ModelMerger.Merge(project.Layers.SelectMany(l => l.Definitions), project.Top,
            project.UiFiles.Where(f => f != edited || text != null).Select(f => f == edited ? LayerLoader.ParseUi(text!) : LayerLoader.LoadUi(f))
                .Concat(project.WorkflowFiles.Select(LayerLoader.LoadWorkflows)).Concat(project.RuleFiles.Select(LayerLoader.LoadRules))
                .Concat(project.EventFiles.Select(LayerLoader.LoadEvents))).Ui;

    public static UiView Load(string path, string? layerName = null)
    {
        var project = Resolve(path);
        var layer = LayerOf(project, layerName);
        var edited = layer.Files.Ui.FirstOrDefault();
        var below = Merge(project, edited, null);
        var own = edited != null && File.Exists(edited) ? EntitiesIn(YamlTree.Parse(File.ReadAllText(edited))) : [];
        var model = project.Merge();
        var classes = model.Classes.ToDictionary(c => c.FullName);
        var origins = Origins(project, layer, edited);
        var entities = below.AllEntities().OrderBy(e => e.FullName, StringComparer.Ordinal).Select(e =>
        {
            var json = Json(e);
            return new UiEntityView(e.FullName, classes.GetValueOrDefault(e.FullName)?.Layer, Members(model, e, classes), json, own.GetValueOrDefault(e.FullName),
                origins.GetValueOrDefault(e.FullName) ?? []);
        }).ToList();
        var languages = new SortedSet<string>(StringComparer.Ordinal) { "" };
        foreach (var e in entities)
            Cultures(e.Below, languages);
        foreach (var o in own.Values)
            Cultures(o, languages);
        var folder = System.IO.Path.GetDirectoryName(project.Path)!;
        return new UiView(Version(project, layer), layer.Name, edited == null ? null : System.IO.Path.GetRelativePath(folder, edited).Replace('\\', '/'),
            [.. languages], entities, AppUrl(folder));
    }

    /// <summary>The address of the project's web app: the first applicationUrl of a launch settings file next to the project file.</summary>
    private static string? AppUrl(string folder)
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

    /// <summary>The units an entity's part of a UI file sets: style, texts, features/Name, lists/complete, ...</summary>
    private static IEnumerable<string> Units(JsonObject entity)
    {
        foreach (var whole in new[] { "style", "texts" })
            if (entity[whole] is JsonObject { Count: > 0 })
                yield return whole;
        foreach (var section in Named)
            if (entity[section] is JsonObject items)
                foreach (var (name, _) in items)
                    yield return $"{section}/{name}";
    }

    /// <summary>Per entity and unit, the highest layer whose UI file sets it, of the files below the edited one.</summary>
    private static Dictionary<string, Dictionary<string, string>> Origins(ResolvedProject project, ResolvedLayer layer, string? edited)
    {
        var layerOf = project.Layers.SelectMany(l => l.Files.Ui.Select(f => (File: f, l.Name))).GroupBy(x => x.File).ToDictionary(g => g.Key, g => g.First().Name);
        var files = project.UiFiles.ToList();
        var below = edited == null ? files.Where(f => layerOf[f] != layer.Name) : files.TakeWhile(f => f != edited);
        var result = new Dictionary<string, Dictionary<string, string>>();
        foreach (var file in below)
            foreach (var (full, entity) in EntitiesIn(YamlTree.Parse(File.ReadAllText(file))))
                foreach (var unit in Units(entity))
                    (result.TryGetValue(full, out var units) ? units : result[full] = [])[unit] = layerOf[file];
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

    /// <summary>An entity's merged UI as a file would write it: columns carry their styles; workflows, rules and events left out.</summary>
    private static JsonObject Json(UiEntityDefinition entity)
    {
        var json = YamlTree.Parse(Serializer.Serialize(entity));
        foreach (var gone in new[] { "workflows", "rules", "events" })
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

    /// <summary>The cultures of texts anywhere in a value: of text styles (title: { "": ..., de: ... }) and of an entity's texts.</summary>
    private static void Cultures(JsonNode? node, ISet<string> cultures)
    {
        void Of(JsonNode? text)
        {
            if (text is JsonObject byCulture)
                foreach (var (culture, value) in byCulture)
                    if (value is JsonValue) cultures.Add(culture);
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
        result.AddRange(entity.CustomFeatures.Select(f => new UiMember(f.Key, "custom", f.Value.DataType)));
        return [.. result.DistinctBy(m => m.Name)];
    }

    // ── Saving ────────────────────────────────────────────────────────────────

    public static (UiView View, IReadOnlyList<string> Written) Save(UiChange change, IProjectStore store)
    {
        var project = Resolve(change.Path);
        var layer = LayerOf(project, change.Layer);
        if (Version(project, layer) != change.Version)
            throw new InvalidOperationException("The project's UI files have changed since they were opened: open them again (the unsaved changes are lost).");
        var files = new Dictionary<string, string>();
        var file = layer.Files.Ui.FirstOrDefault() ?? ModelDesign.NewLayerFile(project, layer, "ui", ".ui.yaml", ["workflows", "rules", "events", "sheets", "code"], files);
        var old = File.Exists(file) ? File.ReadAllText(file) : null;
        var origins = Origins(project, layer, file);
        var text = Write(old, layer.Name, change.Entities, full => origins.GetValueOrDefault(full));

        // The check: the whole model with the file as it would be.
        Merge(project, file, text);

        if (text != old)
            files[file] = text;
        store.Write(files);
        var folder = System.IO.Path.GetDirectoryName(project.Path)!;
        return (Load(project.Path, layer.Name), [.. files.Keys.Select(f => System.IO.Path.GetRelativePath(folder, f).Replace('\\', '/'))]);
    }

    /// <summary>The UI file's text with the entities as given: each where the file has it (in its package, or named in full), new ones in their package.</summary>
    internal static string Write(string? old, string layer, IReadOnlyDictionary<string, JsonObject?> entities,
        Func<string, IReadOnlyDictionary<string, string>?>? origins = null)
    {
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
            if (packages.Count == 0)
                return old ?? "";
            var head = old?.TrimEnd() is { Length: > 0 } comments ? comments + "\n" : $"# The UI of the {layer} layer: how its entities are shown.\n";
            yaml = new YamlText(head + YamlTree.Block(new JsonObject { ["packages"] = packages }));
        }
        else
            foreach (var (full, entity) in entities)
                Put(yaml, full, entity is { Count: > 0 } ? (JsonObject)entity.DeepClone() : null);
        if (origins != null)
            Markers(yaml, origins);
        return yaml.Result;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^#\s*(BEGIN|END) Override\b")]
    private static partial System.Text.RegularExpressions.Regex Marker();

    /// <summary>
    /// "# BEGIN Override of Security" and "# END Override of Security" around each unit the file sets that a layer below
    /// sets too (the highest one named), anew on every save: markers of what no longer overrides go.
    /// </summary>
    private static void Markers(YamlText yaml, Func<string, IReadOnlyDictionary<string, string>?> origins)
    {
        yaml.RemoveComments(Marker());
        static YamlText.At At(IReadOnlyList<string> path) => root => path.Aggregate(root, (map, key) => (YamlMappingNode)YamlText.Get(map, key)!);
        var wrapped = new Dictionary<string, (List<string> Path, SortedSet<string> Layers)>();
        foreach (var (full, entity) in EntitiesIn(YamlTree.Parse(yaml.Result)))
        {
            if (origins(full) is not { Count: > 0 } units)
                continue;
            var (ns, name) = Split(full);
            List<string> where = YamlText.Get(yaml.Root, "entities") is YamlMappingNode named && YamlText.Get(named, full) != null
                ? ["entities", full] : ["packages", ns, "entities", name];
            foreach (var unit in Units(entity))
            {
                if (!units.TryGetValue(unit, out var layer))
                    continue;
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
    }

    private static (string Ns, string Name) Split(string full)
    {
        var dot = full.LastIndexOf('.');
        if (dot <= 0)
            throw new ArgumentException($"'{full}' is no full name (Namespace.Name).");
        return (full[..dot], full[(dot + 1)..]);
    }

    /// <summary>An entity's part of the file as given, or none.</summary>
    private static void Put(YamlText yaml, string full, JsonObject? entity)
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
                YamlTree.Apply(yaml, Named, full, entity);
            return;
        }
        var packages = Map(YamlText.Get(yaml.Root, "packages"));
        var package = packages == null ? null : Map(YamlText.Get(packages, ns));
        var entities = package == null ? null : Map(YamlText.Get(package, "entities"));
        if (entities != null && YamlText.Get(entities, name) != null)
        {
            if (entity != null || entities.Children.Count > 1)
                YamlTree.Apply(yaml, Entities, name, entity);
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
            YamlTree.Apply(yaml, Entities, name, entity);
    }
}
