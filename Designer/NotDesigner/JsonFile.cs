using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Not.Designer;

/// <summary>The JSON files of a project the designer changes (package.json, appsettings.json, the web app's manifest).</summary>
internal static class JsonFile
{
    private static readonly JsonSerializerOptions Layout = new() { WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>A file with comments does not read: writing it would lose them.</summary>
    public static JsonObject Parse(string file, string text)
    {
        try
        {
            return JsonNode.Parse(text) as JsonObject ?? throw new ArgumentException($"'{file}' holds no JSON object.");
        }
        catch (JsonException e)
        {
            throw new ArgumentException($"'{file}' does not read as JSON without comments: {e.Message}");
        }
    }

    /// <summary>The text of a file, with the line breaks and the end <paramref name="like"/> has.</summary>
    public static string Text(JsonObject json, string like)
    {
        var text = json.ToJsonString(Layout) + (like == "" || like.EndsWith('\n') ? "\n" : "");
        return like.Contains("\r\n") ? text.Replace("\n", "\r\n") : text;
    }

    /// <summary>Puts what <paramref name="part"/> says into <paramref name="json"/>: new names go where the alphabet has them if <paramref name="sorted"/> (as npm keeps them), lists get what they do not have.</summary>
    public static void Merge(JsonObject json, JsonObject part, params string[] sorted)
    {
        foreach (var (name, value) in part)
            if (json[name] is JsonObject inner && value is JsonObject innerPart)
            {
                Merge(inner, innerPart);
                if (sorted.Contains(name))
                    json[name] = new JsonObject(inner.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
            }
            else if (json[name] is JsonArray list && value is JsonArray items)
            {
                foreach (var item in items.Where(i => !list.Any(l => JsonNode.DeepEquals(l, i))).ToList())
                    list.Add(item?.DeepClone());
            }
            else
                json[name] = value?.DeepClone();
    }

    /// <summary>Takes what <see cref="Merge"/> put in out again, whatever the values are now; what else is there stays.</summary>
    public static void Remove(JsonObject json, JsonObject part)
    {
        foreach (var (name, value) in part)
        {
            if (json[name] is JsonObject inner && value is JsonObject innerPart)
            {
                Remove(inner, innerPart);
                if (inner.Count > 0)
                    continue;
            }
            else if (json[name] is JsonArray list && value is JsonArray items)
            {
                foreach (var item in list.Where(l => items.Any(i => JsonNode.DeepEquals(l, i))).ToList())
                    list.Remove(item);
                if (list.Count > 0)
                    continue;
            }
            json.Remove(name);
        }
    }
}
