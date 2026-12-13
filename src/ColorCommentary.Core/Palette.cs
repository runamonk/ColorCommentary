using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ColorCommentary.Core;

// Sixteen Base16 colors, base00 to base0F, that a new theme and color scheme are made from.
public sealed record Palette(string Name, string Author, bool Dark, IReadOnlyDictionary<string, string> Colors)
{
    public static readonly string[] Keys = [.. Enumerable.Range(0, 16).Select(i => $"base{i:X2}")];

    // The palettes in a palettes.json. Throws InvalidDataException or JsonException when it isn't right.
    public static List<Palette> Parse(string json)
    {
        if (SublimeJson.ParseObject(json)["palettes"] is not JsonArray list) throw new InvalidDataException("Expected a \"palettes\" list.");
        var result = new List<Palette>();
        foreach (var node in list)
        {
            if (node is not JsonObject item || item["name"]?.GetValue<string>()?.Trim() is not { Length: > 0 } name)
                throw new InvalidDataException("Every palette needs a name.");
            if (result.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"There are two palettes called {name}.");
            var colors = new Dictionary<string, string>();
            foreach (var key in Keys)
            {
                var value = (item["colors"] as JsonObject)?[key]?.GetValue<string>();
                if (value is not { Length: 7 } || value[0] != '#' || !value[1..].All(Uri.IsHexDigit))
                    throw new InvalidDataException($"{name} needs {key} as #RRGGBB.");
                colors[key] = value;
            }
            result.Add(new Palette(name, item["author"]?.GetValue<string>() ?? "", item["variant"]?.GetValue<string>() != "light", colors));
        }
        return result;
    }
}

// The palettes the app knows: its own copy, and newer ones pulled from the repository.
// Raw files aren't GitHub's API, so this doesn't use up its hourly limit; an ETag makes an unchanged file cost nothing.
public sealed class PaletteStore(string folder)
{
    public const string Url = "https://raw.githubusercontent.com/runamonk/ColorCommentary/main/themes/palettes.json";

    private string CachePath => Path.Combine(folder, "palettes.json");
    private string ETagPath => Path.Combine(folder, "palettes.etag");

    public static string Shipped()
    {
        using var stream = typeof(PaletteStore).Assembly.GetManifestResourceStream("palettes.json")
            ?? throw new InvalidDataException("The app's palettes are missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // The shipped ones, with the downloaded copy's on top: newer, and with anything added since.
    public IReadOnlyList<Palette> Load()
    {
        var palettes = Palette.Parse(Shipped());
        try
        {
            if (File.Exists(CachePath))
                foreach (var palette in Palette.Parse(File.ReadAllText(CachePath)))
                {
                    var at = palettes.FindIndex(p => string.Equals(p.Name, palette.Name, StringComparison.OrdinalIgnoreCase));
                    if (at >= 0) palettes[at] = palette;
                    else palettes.Add(palette);
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException) { }
        return [.. palettes.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    // Looked at less than a day ago, so not worth asking again.
    public bool Fresh => File.Exists(ETagPath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(ETagPath) < TimeSpan.FromDays(1);

    // True when there was something new. A broken download is thrown away, keeping what was there.
    public async Task<bool> Refresh(HttpClient http, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        var etag = File.Exists(ETagPath) ? File.ReadAllText(ETagPath).Trim() : "";
        if (etag.Length > 0 && File.Exists(CachePath)) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using var response = await http.SendAsync(request, token);
        Directory.CreateDirectory(folder);
        if (response.StatusCode == HttpStatusCode.NotModified || !response.IsSuccessStatusCode)
        {
            // Not asked again for a day, whether nothing changed or the file isn't there.
            if (File.Exists(ETagPath)) File.SetLastWriteTimeUtc(ETagPath, DateTime.UtcNow);
            else AtomicFile.WriteAllText(ETagPath, "");
            if (response.StatusCode != HttpStatusCode.NotModified) response.EnsureSuccessStatusCode();
            return false;
        }
        var json = await response.Content.ReadAsStringAsync(token);
        Palette.Parse(json);
        AtomicFile.WriteAllText(CachePath, json);
        AtomicFile.WriteAllText(ETagPath, response.Headers.ETag?.ToString() ?? "");
        return true;
    }
}
