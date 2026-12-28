using Not.Schema;
using YamlDotNet.RepresentationModel;

namespace Not.Designer;

/// <summary>
/// The classes and view models of a project's layers by name, each with an identity that stays when it is renamed (its layer and cid):
/// as the files have them, or as they are after a save.
/// </summary>
internal sealed class ClassNames
{
    private readonly List<string> _layers = [];
    private readonly Dictionary<string, string> _namespaces = [];
    private readonly List<(int Layer, string Full, string Id, bool Entity)> _classes = [];

    /// <summary>The full names of all classes and view models.</summary>
    public IReadOnlyList<string> All => [.. _classes.Select(c => c.Full)];

    /// <summary>The namespace of a layer: the one of its files that names it.</summary>
    public static string NamespaceOf(ResolvedLayer layer) => layer.Definitions.Select(d => d.Namespace).FirstOrDefault(n => n != "") ?? "";

    /// <param name="changes">Layers as they shall be; the others as their files have them.</param>
    public static ClassNames Of(ResolvedProject project, IReadOnlyList<LayerChange> changes)
    {
        var names = new ClassNames();
        foreach (var layer in project.Layers)
        {
            var ns = NamespaceOf(layer);
            var change = changes.FirstOrDefault(c => c.Layer == layer.Name);
            void Add(string? own, string name, int cid, bool entity)
                => names._classes.Add((names._layers.Count, ModelMerger.FullName(string.IsNullOrWhiteSpace(own) ? ns : own.Trim(), name), $"{layer.Name}#{cid}", entity));
            foreach (var c in change?.Classes ?? layer.Definitions.SelectMany(d => d.Classes))
                Add(c.Namespace, c.Name, c.Cid, true);
            foreach (var v in change?.ViewModels ?? layer.Definitions.SelectMany(d => d.ViewModels))
                Add(v.Namespace, v.Name, v.Cid, false);
            names._namespaces[layer.Name] = ns;
            names._layers.Add(layer.Name);
        }
        return names;
    }

    /// <summary>
    /// The identity of the class a layer means by a name, found as the model does: by the full name, else in the layer's
    /// namespace, else the only one of that name among the layer's and lower ones; null if there is none.
    /// </summary>
    public string? Find(string layer, string name)
    {
        var seen = _classes.Where(c => c.Entity && c.Layer <= _layers.IndexOf(layer)).ToList();
        string? Exact(string full) => seen.Where(c => c.Full == full).Select(c => c.Id).FirstOrDefault();
        var plain = name.Contains('.') ? [] : seen.Where(c => EntityNames.Plain(c.Full) == name).ToList();
        return Exact(name) ?? Exact(ModelMerger.FullName(_namespaces[layer], name)) ?? (plain.Count == 1 ? plain[0].Id : null);
    }

    /// <summary>How a layer names a class: as before (<paramref name="old"/>) if that still means it, else plainly if it was and can be, else in full.</summary>
    public string NameFor(string layer, string id, string old)
    {
        var full = _classes.First(c => c.Id == id).Full;
        string[] names = old.Contains('.') ? [old, full] : [old, EntityNames.Plain(full), full];
        return names.First(n => n == full || Find(layer, n) == id);
    }

    /// <summary>The classes that have another full name in <paramref name="after"/>, by the one they have here.</summary>
    public IReadOnlyDictionary<string, string> RenamedIn(ClassNames after)
        => _classes.Join(after._classes, c => c.Id, c => c.Id, (old, now) => (Old: old.Full, New: now.Full)).Where(r => r.Old != r.New).ToDictionary(r => r.Old, r => r.New);
}

/// <summary>Entities named in UI, workflow, rule, event and known object files: their sections, commands, menus, steps and references to texts.</summary>
internal static class EntityNames
{
    public static string Plain(string full) => full[(full.LastIndexOf('.') + 1)..];

    /// <summary>The steps and menu items whose "entity" names one.</summary>
    private static readonly HashSet<string> WithEntity = ["create", "selectObject", "reference"];

    /// <summary>
    /// The file with the new names of renamed classes, everything else as it was; a class in another namespace moves to
    /// that package. Expressions and code name no entities the designer could follow.
    /// </summary>
    /// <param name="renames">New full names by the old ones.</param>
    /// <param name="before">The full names of all classes before.</param>
    /// <param name="after">The full names of all classes with the new names.</param>
    public static string Rename(string text, IReadOnlyDictionary<string, string> renames, IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        if (!renames.Keys.Any(old => text.Contains(Plain(old), StringComparison.Ordinal)))
            return text;
        var yaml = new YamlText(text);
        var changes = new List<(YamlScalarNode, string)>();
        var moves = new List<(string Old, string New)>();

        // A plain name means the only class of that name; it stays plain while the new one is the only one, too.
        string? Renamed(string name)
        {
            if (renames.TryGetValue(name, out var full))
                return full;
            var named = name.Contains('.') ? [] : before.Where(b => Plain(b) == name).ToList();
            return named.Count != 1 || !renames.TryGetValue(named[0], out full) ? null : after.Count(a => Plain(a) == Plain(full)) == 1 ? Plain(full) : full;
        }
        // "Entity/Text" or "Entity.Feature"; a feature or form alone names no entity.
        string? RenamedReference(string target)
        {
            var end = target.IndexOf('/') is > 0 and var slash ? slash : target.LastIndexOf('.');
            return end > 0 && Renamed(target[..end]) is { } entity ? entity + target[end..] : null;
        }
        void Walk(YamlNode node, string? parent)
        {
            if (node is YamlSequenceNode list)
                foreach (var item in list)
                    Walk(item, null);
            if (node is not YamlMappingNode map)
                return;
            foreach (var (keyNode, value) in map.Children)
            {
                var key = (keyNode as YamlScalarNode)?.Value;
                var name = value is not YamlScalarNode { Value: { } scalar } ? null
                    : key == "workflowEntity" || (key == "entity" && parent != null && WithEntity.Contains(parent)) ? Renamed(scalar)
                    // The ref of a section is a form of the entity.
                    : key == "ref" && parent != "section" ? RenamedReference(scalar) : null;
                if (name != null)
                    changes.Add(((YamlScalarNode)value, YamlText.Scalar(name)));
                Walk(value, key);
            }
        }
        static IEnumerable<(YamlScalarNode Key, YamlNode Value)> Pairs(YamlNode? node)
            => node is YamlMappingNode map ? map.Children.Where(p => p.Key is YamlScalarNode).Select(p => ((YamlScalarNode)p.Key, p.Value)) : [];

        Walk(yaml.Root, null);
        foreach (var (key, _) in Pairs(YamlText.Get(yaml.Root, "entities")))
            if (renames.TryGetValue(key.Value!, out var full))
                changes.Add((key, YamlText.Key(full)));
        foreach (var (package, definition) in Pairs(YamlText.Get(yaml.Root, "packages")))
            foreach (var (key, _) in Pairs(definition is YamlMappingNode m ? YamlText.Get(m, "entities") : null))
                if (renames.TryGetValue(ModelMerger.FullName(package.Value!, key.Value!), out var full))
                {
                    if (UiDesign.Split(full).Ns == package.Value)
                        changes.Add((key, YamlText.Key(Plain(full))));
                    else
                        moves.Add((ModelMerger.FullName(package.Value!, key.Value!), full));
                }
        yaml.ReplaceScalars(changes);
        foreach (var (old, full) in moves)
            Move(yaml, UiDesign.Split(old), UiDesign.Split(full));
        return yaml.Result;
    }

    private static void Move(YamlText yaml, (string Ns, string Name) from, (string Ns, string Name) to)
    {
        static YamlText.At At(params string[] path) => root => path.Aggregate(root, (map, key) => (YamlMappingNode)YamlText.Get(map, key)!);
        static string In(string key, string block)
            => !block.Contains('\n') ? $"{key}: {block}\n" : $"{key}:\n{string.Concat(block.TrimEnd('\n').Split('\n').Select(l => (l == "" ? "" : "  " + l) + "\n"))}";

        var entity = yaml.Block(At("packages", from.Ns, "entities"), from.Name);
        var package = YamlText.Get(At("packages")(yaml.Root), to.Ns) as YamlMappingNode;
        if (package == null)
            yaml.Set(At("packages"), to.Ns, In("entities", In(YamlText.Key(to.Name), entity)));
        else if (YamlText.Get(package, "entities") is not YamlMappingNode { Children.Count: > 0 })
            yaml.Set(At("packages", to.Ns), "entities", In(YamlText.Key(to.Name), entity));
        else
            yaml.Set(At("packages", to.Ns, "entities"), to.Name, entity);
        UiDesign.Put(yaml, $"{from.Ns}.{from.Name}", null);
    }
}
