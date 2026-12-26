using System.Globalization;
using System.Text.Json.Nodes;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Not.Designer;

/// <summary>
/// YAML trees as JSON, and a JSON value applied to a YAML text in place: what the designer edits of a file that has no
/// fixed shape for it (UI files). Only what differs is written; where a value is the same, its text and comments stay.
/// </summary>
public static class YamlTree
{
    /// <summary>A node as JSON: a plain scalar as null, boolean, number or text the way the UI loader reads it; a quoted one as text.</summary>
    public static JsonNode? ToJson(YamlNode node) => node switch
    {
        YamlMappingNode map => new JsonObject(map.Children.Select(p => KeyValuePair.Create(((YamlScalarNode)p.Key).Value ?? "", ToJson(p.Value)))),
        YamlSequenceNode seq => new JsonArray([.. seq.Children.Select(ToJson)]),
        YamlScalarNode { Style: not ScalarStyle.Plain } s => JsonValue.Create(s.Value),
        YamlScalarNode { Value: null or "" or "~" or "null" } => null,
        YamlScalarNode s when bool.TryParse(s.Value, out var b) => JsonValue.Create(b),
        YamlScalarNode s when long.TryParse(s.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => JsonValue.Create(n),
        YamlScalarNode s when double.TryParse(s.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => JsonValue.Create(d),
        YamlScalarNode s => JsonValue.Create(s.Value),
        _ => null,
    };

    /// <summary>A YAML text's root mapping as JSON.</summary>
    public static JsonObject Parse(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        return stream.Documents.FirstOrDefault()?.RootNode is YamlMappingNode root ? (JsonObject)ToJson(root)! : [];
    }

    private static string Scalar(JsonNode? value) => value?.GetValueKind() switch
    {
        null or System.Text.Json.JsonValueKind.Null => "null",
        System.Text.Json.JsonValueKind.True => "true",
        System.Text.Json.JsonValueKind.False => "false",
        System.Text.Json.JsonValueKind.Number => value.ToJsonString(),
        _ => YamlText.Scalar(value.GetValue<string>()),
    };

    /// <summary>A value on one line: { a: 1, b: [x, y] }.</summary>
    public static string Flow(JsonNode? value) => value switch
    {
        JsonObject o => o.Count == 0 ? "{}" : $"{{ {string.Join(", ", o.Select(p => $"{YamlText.Scalar(p.Key)}: {Flow(p.Value)}"))} }}",
        JsonArray a => $"[{string.Join(", ", a.Select(Flow))}]",
        _ => Scalar(value),
    };

    /// <summary>
    /// A value as block lines, indented from 0 (a mapping's keys, a sequence's dashes); short parts stay on one line.
    /// Ends with a line break, so it goes below its key even when it is a single line (lookups:\n  default: { ... }).
    /// </summary>
    public static string Block(JsonNode value)
    {
        var lines = new List<string>();
        void Add(JsonNode? node, int indent)
        {
            var pad = new string(' ', indent);
            switch (node)
            {
                case JsonObject o:
                    foreach (var (key, v) in o)
                        if (Short(v)) lines.Add($"{pad}{YamlText.Scalar(key)}: {Flow(v)}");
                        else { lines.Add($"{pad}{YamlText.Scalar(key)}:"); Add(v, indent + 2); }
                    break;
                case JsonArray a:
                    foreach (var item in a)
                        if (Short(item)) lines.Add($"{pad}- {Flow(item)}");
                        else
                        {
                            var at = lines.Count;
                            Add(item, indent + 2);
                            lines[at] = $"{pad}- {lines[at].TrimStart()}";
                        }
                    break;
                default:
                    lines.Add(pad + Scalar(node));
                    break;
            }
        }
        Add(value, 0);
        return string.Join('\n', lines) + "\n";
    }

    /// <summary>Short enough for one line: a scalar, or a flow form of at most 70 characters nested at most twice ({ style: { title: X } }).</summary>
    private static bool Short(JsonNode? value) => value is not (JsonObject or JsonArray) || Depth(value) <= 2 && Flow(value).Length <= 70;

    private static int Depth(JsonNode? value) => value switch
    {
        JsonObject o => 1 + o.Select(p => Depth(p.Value)).DefaultIfEmpty(0).Max(),
        JsonArray a => 1 + a.Select(Depth).DefaultIfEmpty(0).Max(),
        _ => 0,
    };

    /// <summary>A value as it is written after its key: one line if short, else block lines.</summary>
    public static string Render(JsonNode? value) => Short(value) ? Flow(value) : Block(value!);

    /// <summary>Whether a node holds the given value (scalars by their text as read; mappings without regard to key order).</summary>
    public static bool Same(YamlNode node, JsonNode? value) => (node, value) switch
    {
        (YamlMappingNode m, JsonObject o) => m.Children.Count == o.Count
            && o.All(p => YamlText.Get(m, p.Key) is { } child && Same(child, p.Value)),
        (YamlSequenceNode s, JsonArray a) => s.Children.Count == a.Count && s.Children.Zip(a).All(x => Same(x.First, x.Second)),
        (YamlScalarNode, not (JsonObject or JsonArray)) => JsonNode.DeepEquals(ToJson(node), value),
        _ => false,
    };

    /// <summary>
    /// Makes a key of a mapping hold a value (null: no key): a mapping is changed key by key where it is written in
    /// block style, anything else replaced only if it differs. A new key goes before the first of <paramref name="before"/>.
    /// </summary>
    public static void Apply(YamlText yaml, YamlText.At at, string key, JsonNode? value, params string[] before)
    {
        var map = at(yaml.Root);
        var existing = YamlText.Get(map, key);
        if (value is JsonObject { Count: 0 })
            value = null;
        if (value == null)
        {
            if (existing != null)
                yaml.Set(at, key, null);
            return;
        }
        var flowParent = YamlText.IsFlow(map);
        if (existing == null)
        {
            yaml.Set(at, key, flowParent ? Flow(value) : Render(value), before);
            return;
        }
        if (Same(existing, value))
            return;
        if (value is JsonObject wanted && existing is YamlMappingNode { Children.Count: > 0 } current && !YamlText.IsFlow(current))
        {
            YamlMappingNode Child(YamlMappingNode root) => (YamlMappingNode)YamlText.Get(at(root), key)!;
            var keys = wanted.Select(p => p.Key).ToList();
            // New and changed keys first, then the ones to go: the mapping never becomes empty on the way.
            for (var i = 0; i < keys.Count; i++)
                Apply(yaml, Child, keys[i], wanted[keys[i]], [.. keys.Skip(i + 1)]);
            foreach (var gone in current.Children.Keys.OfType<YamlScalarNode>().Select(k => k.Value ?? "").Where(k => !wanted.ContainsKey(k)).ToList())
                yaml.Set(Child, gone, null);
            return;
        }
        // A flow value stays on one line while it fits; a block one stays in block style.
        yaml.Set(at, key, flowParent || YamlText.IsFlow(existing) && Short(value) ? Flow(value) : Render(value));
    }
}
