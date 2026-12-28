using System.Globalization;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Not.Schema;

public static class LayerLoader
{
    // Unknown keys throw (YamlDotNet default), so typos in model files fail loudly.
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithNodeDeserializer(new UntypedScalars(), s => s.OnTop())
        .Build();

    /// <summary>
    /// Values without a declared type (open styles): a plain scalar becomes null, a boolean, a whole or a decimal
    /// number when it reads as one; a quoted scalar stays text, so <c>mask: "000"</c> keeps its zeros.
    /// </summary>
    private sealed class UntypedScalars : INodeDeserializer
    {
        public bool Deserialize(IParser reader, Type expectedType, Func<IParser, Type, object?> nestedObjectDeserializer,
            out object? value, ObjectDeserializer rootDeserializer)
        {
            value = null;
            if (expectedType != typeof(object) || !reader.TryConsume<Scalar>(out var scalar))
                return false;
            var text = scalar.Value;
            value = scalar.Style != ScalarStyle.Plain ? text
                : text is "" or "~" or "null" ? null
                : bool.TryParse(text, out var b) ? b
                : long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n
                : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d
                : text;
            return true;
        }
    }

    public static LayerDefinition Parse(string yaml)
        => Deserializer.Deserialize<LayerDefinition?>(yaml)
           ?? throw new ModelDefinitionException("Model file is empty.");

    public static LayerDefinition Load(string path) => Parse(File.ReadAllText(path));

    /// <summary>A UI file; it belongs to no layer: the configured order of the UI files decides what overlays what.</summary>
    public static UiDefinition ParseUi(string yaml)
    {
        var ui = Deserializer.Deserialize<UiDefinition?>(InlineStyles(yaml)) ?? new UiDefinition();
        if (Declared(ui).FirstOrDefault(e => e.Ui.Workflows.Count > 0) is { Name: not null } entity)
            throw new ModelDefinitionException($"UI of '{entity.Name}': workflows belong in workflow files.");
        if (Declared(ui).FirstOrDefault(e => e.Ui.Rules.Count > 0) is { Name: not null } ruled)
            throw new ModelDefinitionException($"UI of '{ruled.Name}': rules belong in rule files.");
        if (Declared(ui).FirstOrDefault(e => e.Ui.Events.Count > 0) is { Name: not null } evented)
            throw new ModelDefinitionException($"UI of '{evented.Name}': events belong in event files.");
        if (Declared(ui).FirstOrDefault(e => e.Ui.Knowns.Count > 0) is { Name: not null } known)
            throw new ModelDefinitionException($"UI of '{known.Name}': known objects belong in known object files.");
        return ui;
    }

    public static UiDefinition LoadUi(string path) => ParseUi(File.ReadAllText(path));

    /// <summary>
    /// A workflow file: like a UI file, but its entities hold workflows only. Workflow files overlay the UI files and
    /// each other in their configured order; a workflow replaces one of the same type and name.
    /// </summary>
    public static UiDefinition ParseWorkflows(string yaml)
    {
        var ui = Entities(yaml, "A workflow file declares workflows only");
        var empty = new UiEntityDefinition();
        foreach (var (name, entity) in Declared(ui))
        {
            var workflows = entity.Workflows;
            entity.Workflows = [];
            if (System.Text.Json.JsonSerializer.Serialize(entity, UiJson.Options) != System.Text.Json.JsonSerializer.Serialize(empty, UiJson.Options))
                throw new ModelDefinitionException($"Workflows of '{name}': a workflow file declares workflows only.");
            entity.Workflows = workflows;
        }
        return ui;
    }

    public static UiDefinition LoadWorkflows(string path) => ParseWorkflows(File.ReadAllText(path));

    /// <summary>
    /// A rule file: like a UI file, but its entities hold rules only. Rule files overlay the UI and workflow files and each
    /// other in their configured order; a rule replaces one of the same name.
    /// </summary>
    public static UiDefinition ParseRules(string yaml)
    {
        var ui = Entities(yaml, "A rule file declares rules only");
        var empty = System.Text.Json.JsonSerializer.Serialize(new UiEntityDefinition(), UiJson.Options);
        foreach (var (name, entity) in Declared(ui))
        {
            var rules = entity.Rules;
            entity.Rules = [];
            if (System.Text.Json.JsonSerializer.Serialize(entity, UiJson.Options) != empty)
                throw new ModelDefinitionException($"Rules of '{name}': a rule file declares rules only.");
            entity.Rules = rules;
        }
        return ui;
    }

    public static UiDefinition LoadRules(string path) => ParseRules(File.ReadAllText(path));

    /// <summary>
    /// An event file: like a UI file, but its entities hold events only. Event files overlay the rule files and each
    /// other in their configured order; an event replaces one of the same name.
    /// </summary>
    public static UiDefinition ParseEvents(string yaml)
    {
        var ui = Entities(yaml, "An event file declares events only");
        var empty = System.Text.Json.JsonSerializer.Serialize(new UiEntityDefinition(), UiJson.Options);
        foreach (var (name, entity) in Declared(ui))
        {
            var events = entity.Events;
            entity.Events = [];
            if (System.Text.Json.JsonSerializer.Serialize(entity, UiJson.Options) != empty)
                throw new ModelDefinitionException($"Events of '{name}': an event file declares events only.");
            entity.Events = events;
        }
        return ui;
    }

    public static UiDefinition LoadEvents(string path) => ParseEvents(File.ReadAllText(path));

    /// <summary>
    /// A known object file of <paramref name="layer"/>: like a UI file, but its entities hold known objects only. Their
    /// names become fields of the layer's class, so each is there once (but "#", which gets none).
    /// </summary>
    public static UiDefinition ParseKnowns(string yaml, string layer = "")
    {
        var ui = Entities(yaml, "A known object file declares known objects only");
        var empty = System.Text.Json.JsonSerializer.Serialize(new UiEntityDefinition(), UiJson.Options);
        var names = new HashSet<string>();
        foreach (var (name, entity) in Declared(ui))
        {
            var knowns = entity.Knowns;
            entity.Knowns = [];
            if (System.Text.Json.JsonSerializer.Serialize(entity, UiJson.Options) != empty)
                throw new ModelDefinitionException($"Known objects of '{name}': a known object file declares known objects only.");
            entity.Knowns = knowns;
            foreach (var known in knowns)
            {
                known.Name ??= "";   // name: # without quotes is a comment
                if (known.Name != UiKnown.Unnamed && !names.Add(known.Name))
                    throw new ModelDefinitionException($"Known objects of '{name}': the name '{known.Name}' is used twice in the file.");
                known.Layer = layer;
            }
        }
        return ui;
    }

    public static UiDefinition LoadKnowns(string path, string layer = "") => ParseKnowns(File.ReadAllText(path), layer);

    /// <summary>A file that only has entities: what belongs to the whole UI (the accent) is for UI files.</summary>
    private static UiDefinition Entities(string yaml, string only)
    {
        var ui = Deserializer.Deserialize<UiDefinition?>(yaml) ?? new UiDefinition();
        return ui.Accent == null ? ui : throw new ModelDefinitionException($"{only}: the accent belongs in a UI file.");
    }

    private static IEnumerable<(string Name, UiEntityDefinition Ui)> Declared(UiDefinition ui)
        => ui.Packages.SelectMany(p => p.Value.Entities.Select(e => ($"{p.Key}.{e.Key}", e.Value)))
            .Concat(ui.Entities.Select(e => (e.Key, e.Value)));

    private static readonly (string Placed, string Styles)[] Placements =
        [("columns", "columnStyles")];

    /// <summary>
    /// A column may carry its style inline: <c>columns: [Name, { name: Phone, style: { width: 120 } }]</c> is read as
    /// <c>columns: [Name, Phone]</c> plus <c>columnStyles: { Phone: { width: 120 } }</c>, so merging only knows names;
    /// <c>columnStyles</c> itself is not written in files. A lookup's <c>filterFeatures</c> are elements of their own:
    /// a plain name there is read as <c>{ name: ... }</c>.
    /// </summary>
    private static string InlineStyles(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        if (stream.Documents is not [{ RootNode: YamlMappingNode ui }])
            return yaml;

        var changed = false;
        Walk(ui);
        if (!changed)
            return yaml; // untouched files keep their own line numbers in errors
        var text = new StringWriter();
        stream.Save(text, assignAnchors: false);
        return text.ToString();

        void Walk(YamlNode node)
        {
            if (node is YamlSequenceNode sequence)
                foreach (var child in sequence)
                    Walk(child);
            if (node is not YamlMappingNode map)
                return;
            foreach (var (placed, styles) in Placements)
            {
                if (map.Children.TryGetValue(styles, out var given))
                    throw new ModelDefinitionException(
                        $"Line {given.Start.Line}: set a feature's style where it is placed: {placed}: [{{ name: <feature>, style: {{ ... }} }}].");
                if (map.Children.TryGetValue(placed, out var entries) && entries is YamlSequenceNode list)
                    Inline(map, list, styles);
            }
            if (map.Children.TryGetValue("filterFeatures", out var filters) && filters is YamlSequenceNode filterList)
                for (var i = 0; i < filterList.Children.Count; i++)
                    if (filterList.Children[i] is YamlScalarNode name)
                    {
                        filterList.Children[i] = new YamlMappingNode(new YamlScalarNode("name"), new YamlScalarNode(name.Value));
                        changed = true;
                    }
            foreach (var child in map.Children.Values.ToList())
                Walk(child);
        }

        void Inline(YamlMappingNode owner, YamlSequenceNode list, string stylesKey)
        {
            for (var i = 0; i < list.Children.Count; i++)
            {
                if (list.Children[i] is not YamlMappingNode entry)
                    continue;
                var at = $"Line {entry.Start.Line}";
                if (!entry.Children.TryGetValue("name", out var f) || f is not YamlScalarNode { Value: { Length: > 0 } field }
                    || entry.Children.Keys.Any(k => k.ToString() is not ("name" or "style")))
                    throw new ModelDefinitionException($"{at}: a placed feature is a name or {{ name: <feature>, style: {{ ... }} }}.");
                list.Children[i] = new YamlScalarNode(field);
                changed = true;
                if (!entry.Children.TryGetValue("style", out var style))
                    continue;
                if (!owner.Children.TryGetValue(stylesKey, out var byField))
                    owner.Children[stylesKey] = byField = new YamlMappingNode();
                ((YamlMappingNode)byField).Children[field] = style; // a field placed twice: the later style wins
            }
        }
    }
}

public class ModelDefinitionException(string message) : Exception(message);
