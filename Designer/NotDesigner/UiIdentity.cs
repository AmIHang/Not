using System.Text.Json.Nodes;
using Not.Schema;

namespace Not.Designer;

/// <summary>
/// What makes an entry of an entity's workflows, rules, events or known objects the same one in two files, as the merger matches them:
/// a workflow by its type and name, a rule by its name (else its kind and features: unique:Code), an event by its name
/// (cascadeDelete:Children for one that has none), a known object by its name (one named "#" by its key).
/// </summary>
public static class UiIdentity
{
    /// <summary>The sections that are lists of such entries.</summary>
    public static readonly string[] Lists = ["workflows", "rules", "events", "knowns"];

    private static string? Text(JsonNode? node) => node is JsonValue v ? v.ToString() : null;

    public static string? Of(string section, JsonObject item) => section switch
    {
        "workflows" => Text(item["name"]) is { } name ? $"{Text(item["type"]) ?? "Custom"}:{name}" : null,
        "rules" => Text(item["name"]) ?? RuleName(item),
        "events" => Text(item["name"]) ?? (Text(item["cascadeDelete"]) is { } c ? $"cascadeDelete:{c}" : null),
        "knowns" => Text(item["name"]) is UiKnown.Unnamed ? UiKnown.Unnamed + item["key"]?.ToJsonString() : Text(item["name"]),
        _ => null,
    };

    /// <summary>A rule's name from its kind and features, as the merger gives it; null for an expression rule or a group.</summary>
    private static string? RuleName(JsonObject r)
    {
        string? Feature(string kind) => Text(r[kind]?["feature"]);
        if (r["unique"] is JsonArray unique) return $"unique:{string.Join(",", unique.Select(Text))}";
        if (Text(r["required"]) is { } required) return $"required:{required}";
        foreach (var kind in new[] { "range", "length", "regex" })
            if (r[kind] is JsonObject) return $"{kind}:{Feature(kind)}";
        if (Text(r["noCycle"]) is { } noCycle) return $"noCycle:{noCycle}";
        if (Text(r["emptyOnDelete"]) is { } empty) return $"emptyOnDelete:{empty}";
        return null;
    }
}
