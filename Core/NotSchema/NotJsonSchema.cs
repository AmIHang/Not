using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using YamlDotNet.Serialization;

namespace Not.Schema;

/// <summary>
/// A kind of project file and its JSON schema: <see cref="Name"/>.schema.json, for the files <see cref="Pattern"/> matches
/// (a model file has no suffix of its own: the project file names it). <see cref="Sections"/>: of a UI-like file, the
/// sections its entities may hold (null: all but those of the other kinds).
/// </summary>
public sealed record ProjectFileKind(string Name, string Pattern, string Title, Type Root, string[]? Sections = null);

/// <summary>
/// The JSON schemas of the project files, made from the classes the loader reads them into: what a key is called (camel
/// case, or its alias), what it holds, and its documentation. Editors (YAML extension of VS Code) and AI agents check
/// the files with them; unknown keys are not allowed, as the loader does not allow them either.
/// </summary>
public static partial class NotJsonSchema
{
    private static readonly string[] OwnFiles = ["workflows", "rules", "events", "knowns"];

    public static IReadOnlyList<ProjectFileKind> Kinds { get; } =
    [
        new("notproject", "*.notproject", "Not project", typeof(NotProjectDefinition)),
        new("model", "*.yaml", "Not model layer", typeof(LayerDefinition)),
        new("sheets", "*.sheets.yaml", "Not designer sheets", typeof(SheetsDefinition)),
        new("ui", "*.ui.yaml", "Not UI", typeof(UiDefinition)),
        new("workflows", "*.workflows.yaml", "Not workflows", typeof(UiDefinition), ["workflows"]),
        new("rules", "*.rules.yaml", "Not rules", typeof(UiDefinition), ["rules"]),
        new("events", "*.events.yaml", "Not events", typeof(UiDefinition), ["events"]),
        new("knowns", "*.knowns.yaml", "Not known objects", typeof(UiDefinition), ["knowns"]),
    ];

    public static ProjectFileKind Kind(string name) => Kinds.FirstOrDefault(k => k.Name == name)
        ?? throw new ArgumentException($"There is no schema '{name}'; there are {string.Join(", ", Kinds.Select(k => k.Name))}.");

    /// <summary>The schema's text, as Schemas/&lt;name&gt;.schema.json has it.</summary>
    public static string Write(ProjectFileKind kind) => Generate(kind).ToJsonString(new JsonSerializerOptions { WriteIndented = true }).ReplaceLineEndings("\n") + "\n";

    public static JsonObject Generate(ProjectFileKind kind)
    {
        var definitions = new SortedDictionary<string, JsonObject>(StringComparer.Ordinal);
        var root = ObjectOf(kind.Root, kind, definitions);
        var schema = new JsonObject
        {
            ["$schema"] = "http://json-schema.org/draft-07/schema#",
            ["title"] = kind.Title,
        };
        foreach (var (key, value) in root.ToList())
        {
            root.Remove(key);
            schema[key] = value;
        }
        if (definitions.Count > 0)
            schema["definitions"] = new JsonObject(definitions.Select(d => KeyValuePair.Create(d.Key, (JsonNode?)d.Value)));
        return schema;
    }

    // ── Types ─────────────────────────────────────────────────────────────────

    private static JsonObject ObjectOf(Type type, ProjectFileKind kind, SortedDictionary<string, JsonObject> definitions)
    {
        var properties = new JsonObject();
        var nullability = new NullabilityInfoContext();
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.CanRead && p.SetMethod is { IsPublic: true } && p.GetCustomAttribute<YamlIgnoreAttribute>() == null))
        {
            var key = KeyOf(property);
            if (!Allowed(type, key, kind))
                continue;
            var schema = Special(type, key, kind, definitions)
                ?? SchemaOf(property.PropertyType, nullability.Create(property).WriteState == NullabilityState.Nullable, kind, definitions);
            if (Documentation(property) is { } text)
                schema["description"] = text;
            properties[key] = schema;
        }
        var result = new JsonObject { ["type"] = "object" };
        if (Documentation(type) is { } description)
            result["description"] = description;
        result["properties"] = properties;
        result["additionalProperties"] = false;
        return result;
    }

    private static JsonObject SchemaOf(Type type, bool nullable, ProjectFileKind kind, SortedDictionary<string, JsonObject> definitions)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
            return SchemaOf(underlying, true, kind, definitions);
        JsonObject schema;
        if (type == typeof(object))
            return new JsonObject();   // open: text, a number, a list or a mapping
        if (type == typeof(string))
            schema = Primitive("string");
        else if (type == typeof(bool))
            schema = Primitive("boolean");
        else if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte))
            schema = Primitive("integer");
        else if (type == typeof(double) || type == typeof(float) || type == typeof(decimal))
            schema = Primitive("number");
        else if (type == typeof(Guid))
            schema = new JsonObject { ["type"] = "string", ["pattern"] = "^[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}$" };
        else if (type.IsEnum)
            schema = new JsonObject
            {
                ["type"] = "string",
                ["enum"] = new JsonArray([.. Enum.GetNames(type).Select(n => (JsonNode)JsonValue.Create(CamelCase(n)))]),
            };
        else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            schema = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = SchemaOf(type.GetGenericArguments()[1], false, kind, definitions),
            };
        else if (type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type) && type.IsGenericType)
            schema = new JsonObject { ["type"] = "array", ["items"] = SchemaOf(type.GetGenericArguments()[0], false, kind, definitions) };
        else if (type.IsClass)
        {
            if (!definitions.ContainsKey(type.Name))
            {
                definitions[type.Name] = new JsonObject();   // before its properties: a type may hold itself (if: then: [...])
                definitions[type.Name] = ObjectOf(type, kind, definitions);
            }
            var reference = new JsonObject { ["$ref"] = $"#/definitions/{type.Name}" };
            return nullable ? new JsonObject { ["anyOf"] = new JsonArray(reference, Primitive("null")) } : reference;
        }
        else
            throw new NotSupportedException($"No schema for {type}.");
        if (nullable && schema["type"] is JsonValue single)
            schema["type"] = new JsonArray(single.GetValue<string>(), "null");
        return schema;
    }

    private static JsonObject Primitive(string type) => new() { ["type"] = type };

    /// <summary>The key as the YAML files write it: the alias, else camel case.</summary>
    private static string KeyOf(PropertyInfo property)
        => property.GetCustomAttribute<YamlMemberAttribute>() is { Alias: { Length: > 0 } alias } ? alias : CamelCase(property.Name);

    private static string CamelCase(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>
    /// What a file kind's entities may hold: a workflow, rule, event or known object file only its own section, a UI file all but those.
    /// Column styles are no key of files (columns carry them inline).
    /// </summary>
    private static bool Allowed(Type type, string key, ProjectFileKind kind)
    {
        if (type == typeof(UiListDefinition) && key == "columnStyles")
            return false;
        if (type == typeof(UiDefinition) && key == "accent")
            return kind.Sections == null;
        if (type != typeof(UiEntityDefinition))
            return true;
        return kind.Sections is { } sections ? sections.Contains(key) : !OwnFiles.Contains(key);
    }

    /// <summary>Keys the loader reads in a shape of their own.</summary>
    private static JsonObject? Special(Type type, string key, ProjectFileKind kind, SortedDictionary<string, JsonObject> definitions)
    {
        if (type == typeof(UiListDefinition) && key == "columns")
            return new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["anyOf"] = new JsonArray(Primitive("string"), new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject { ["name"] = Primitive("string"), ["style"] = new JsonObject { ["type"] = new JsonArray("object", "null") } },
                        ["required"] = new JsonArray("name"),
                        ["additionalProperties"] = false,
                    }),
                },
            };
        if (type == typeof(UiLookupDefinition) && key == "filterFeatures")
            return new JsonObject
            {
                ["type"] = new JsonArray("array", "null"),
                ["items"] = new JsonObject { ["anyOf"] = new JsonArray(Primitive("string"), SchemaOf(typeof(UiFilterFeature), false, kind, definitions)) },
            };
        if (type == typeof(UiDefinition) && key == "accent")
            return new JsonObject
            {
                ["anyOf"] = new JsonArray(Primitive("string"), new JsonObject { ["type"] = "object", ["additionalProperties"] = Primitive("string") }),
            };
        if (type == typeof(NotProjectDefinition) && key == "languages")
            return new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject { ["type"] = "string", ["pattern"] = NotProjectLoader.LanguagePattern },
                ["uniqueItems"] = true,
            };
        if (type == typeof(AssociationEndDefinition) && key == "multiplicity")
            return new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("0..1", "1", "*") };
        return null;
    }

    // ── Documentation ─────────────────────────────────────────────────────────

    /// <summary>The summaries of the assembly's XML documentation (NotSchema.xml next to it), by member id; none without the file.</summary>
    private static readonly Lazy<Dictionary<string, string>> Summaries = new(() =>
    {
        var file = Path.ChangeExtension(typeof(NotJsonSchema).Assembly.Location, ".xml");
        if (!File.Exists(file))
            return [];
        return XDocument.Load(file).Descendants("member")
            .Where(m => m.Attribute("name") != null && m.Element("summary") != null)
            .ToDictionary(m => m.Attribute("name")!.Value, m => Text(m.Element("summary")!));
    });

    private static string? Documentation(PropertyInfo property) => Summaries.Value.GetValueOrDefault($"P:{property.DeclaringType!.FullName}.{property.Name}");

    private static string? Documentation(Type type) => Summaries.Value.GetValueOrDefault($"T:{type.FullName}");

    /// <summary>A summary as plain text: references by their name, code as it is, on one line.</summary>
    private static string Text(XElement summary)
    {
        var copy = new XElement(summary);
        foreach (var see in copy.Descendants().Where(e => e.Name.LocalName is "see" or "paramref" or "typeparamref").ToList())
        {
            var name = see.Attribute("cref")?.Value ?? see.Attribute("langword")?.Value ?? see.Attribute("name")?.Value ?? see.Value;
            see.ReplaceWith(new XText(see.Value is { Length: > 0 } text ? text : name[(name.LastIndexOfAny([':', '.']) + 1)..]));
        }
        return Whitespace().Replace(copy.Value, " ").Trim();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
