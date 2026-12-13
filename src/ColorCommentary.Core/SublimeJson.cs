using System.Text.Json;
using System.Text.Json.Nodes;

namespace ColorCommentary.Core;

// Sublime's files are JSON with comments and trailing commas.
public static class SublimeJson
{
    public static readonly JsonDocumentOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // Throws JsonException when it isn't JSON at all.
    public static JsonObject ParseObject(string text) =>
        JsonNode.Parse(text, documentOptions: Options) as JsonObject ?? throw new JsonException("Expected a JSON object.");

    public static string Write(JsonNode node) => node.ToJsonString(WriteOptions).Replace("  ", "\t") + "\n";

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
