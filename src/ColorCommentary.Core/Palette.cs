namespace ColorCommentary.Core;

// Sixteen Base16 colors, base00 to base0F, that a default theme is built from.
public sealed record Palette(string Name, string Author, bool Dark, IReadOnlyDictionary<string, string> Colors)
{
    public static readonly string[] Keys = [.. Enumerable.Range(0, 16).Select(i => $"base{i:X2}")];
}
