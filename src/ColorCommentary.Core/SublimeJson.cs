using System.Text.Json;
using System.Text.Json.Nodes;

namespace ColorCommentary.Core;

// Sublime's files are JSON with comments and trailing commas.
public static class SublimeJson
{
    public static readonly JsonDocumentOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true, IndentCharacter = '\t', IndentSize = 1,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // Throws JsonException when it isn't JSON at all. A repeated key keeps its last value, as in Sublime.
    public static JsonObject ParseObject(string text)
    {
        using var document = JsonDocument.Parse(text, Options);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("Expected a JSON object.");
        return (JsonObject)Node(document.RootElement)!;
    }

    private static JsonNode? Node(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var json = new JsonObject();
                foreach (var property in element.EnumerateObject()) json[property.Name] = Node(property.Value);
                return json;
            case JsonValueKind.Array:
                return new JsonArray(element.EnumerateArray().Select(Node).ToArray());
            case JsonValueKind.Null:
                return null;
            default:
                return JsonValue.Create(element.Clone());
        }
    }

    public static string Write(JsonNode node) => node.ToJsonString(WriteOptions) + "\n";

    // Settings files may repeat a key; the last one counts, as in Sublime.
    public static string? ReadString(string text, string key)
    {
        using var document = JsonDocument.Parse(text, Options);
        string? value = null;
        if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in document.RootElement.EnumerateObject())
            if (property.Name == key) value = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
        return value;
    }
}
