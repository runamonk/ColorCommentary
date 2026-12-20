using System.Text.Json;

namespace ColorCommentary.Core;

// A null DarkTheme follows Windows. MergeFolder and TextFolder override where the programs are found.
// The window's place and size are its normal ones, kept while it's maximized too.
public sealed record CommentarySettings(string? ColorTheme = null, bool? DarkTheme = null,
    bool AutoUpdateApp = true, int AppCheckHours = 24, DateTime? AppCheckUtc = null, string? LastVersion = null,
    string? MergeFolder = null, string? TextFolder = null, string? LastProduct = null, bool LastWasScheme = false,
    int? WindowX = null, int? WindowY = null, double? WindowWidth = null, double? WindowHeight = null, bool WindowMaximized = false)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static CommentarySettings Read(string path)
    {
        try { return JsonSerializer.Deserialize<CommentarySettings>(File.ReadAllText(path), JsonOptions) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save(string path) => AtomicFile.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
}
