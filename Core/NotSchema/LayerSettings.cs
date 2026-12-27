using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Not.Schema;

/// <summary>
/// The settings of module services in the layers' <c>settings:</c> files: per service name its values, as the
/// service's settings class has them, e.g.
/// <code>
/// Mail:
///   DefaultSender: no-reply@example.com
///   Retries: 3
/// </code>
/// The files apply in layer order: a later one sets single values over those of an earlier one (a list as a whole).
/// The result is flat, as configuration keys: <c>Mail:DefaultSender</c>, a list's items as <c>Name:0</c>, <c>Name:1</c>.
/// </summary>
public static class LayerSettings
{
    public static IReadOnlyDictionary<string, string?> Merge(IEnumerable<string> files)
        => MergeTexts(files.Select(f => (f, File.ReadAllText(f))));

    /// <summary>The files' texts with the names to report them by, in layer order.</summary>
    public static IReadOnlyDictionary<string, string?> MergeTexts(IEnumerable<(string Name, string Yaml)> files)
    {
        var merged = Map();
        foreach (var (name, yaml) in files)
        {
            var stream = new YamlStream();
            try
            {
                stream.Load(new StringReader(yaml));
            }
            catch (YamlException e)
            {
                throw new ModelDefinitionException($"Settings file '{name}': {e.Message}");
            }
            if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is YamlScalarNode { Value: null or "" })
                continue;
            if (stream.Documents[0].RootNode is not YamlMappingNode root)
                throw new ModelDefinitionException($"Settings file '{name}': it must map service names to their settings.");
            foreach (var (key, value) in root.Children)
            {
                var service = ((YamlScalarNode)key).Value ?? "";
                if (value is not YamlMappingNode settings)
                    throw new ModelDefinitionException($"Settings file '{name}', service '{service}': its settings must be a mapping of names to values.");
                Overlay(merged, service, settings);
            }
        }
        var flat = new SortedDictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Flatten(merged, "", flat);
        return flat;
    }

    private static Dictionary<string, object?> Map() => new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A mapping goes into the one there (value by value); anything else takes the place of what was there.</summary>
    private static void Overlay(Dictionary<string, object?> into, string key, YamlNode node)
    {
        if (node is YamlMappingNode mapping)
        {
            if (into.GetValueOrDefault(key) is not Dictionary<string, object?> existing)
                into[key] = existing = Map();
            foreach (var (k, v) in mapping.Children)
                Overlay(existing, ((YamlScalarNode)k).Value ?? "", v);
        }
        else
            into[key] = Value(node);
    }

    private static object? Value(YamlNode node) => node switch
    {
        YamlScalarNode scalar => scalar.Style == ScalarStyle.Plain && scalar.Value is "~" or "null" or "" ? null : scalar.Value,
        YamlSequenceNode sequence => sequence.Children.Select(Value).ToList(),
        YamlMappingNode mapping => mapping.Children.ToDictionary(c => ((YamlScalarNode)c.Key).Value ?? "", c => Value(c.Value), StringComparer.OrdinalIgnoreCase),
        _ => null,
    };

    private static void Flatten(object? value, string prefix, IDictionary<string, string?> into)
    {
        switch (value)
        {
            case Dictionary<string, object?> map:
                foreach (var (k, v) in map)
                    Flatten(v, prefix == "" ? k : $"{prefix}:{k}", into);
                break;
            case List<object?> list:
                for (var i = 0; i < list.Count; i++)
                    Flatten(list[i], $"{prefix}:{i}", into);
                break;
            default:
                into[prefix] = (string?)value;
                break;
        }
    }
}
