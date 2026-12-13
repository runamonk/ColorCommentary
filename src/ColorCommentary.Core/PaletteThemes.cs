using System.Text.Json.Nodes;

namespace ColorCommentary.Core;

// A new UI theme and color scheme made from a palette, both in User and both named after it.
// Each starts from a template that refers to base00-base0F, so changing one of those later recolors the lot.
public static class PaletteThemes
{
    public sealed record Made(string Theme, string Scheme);

    // The program finds a theme's color schemes by the theme's name, in these settings files.
    private static string[] Areas(SublimeInstall install) =>
        install.Product == SublimeProduct.Merge ? [.. ThemeWriter.MergeAreas, "Widget"] : ["Widget"];

    // Null when the name will do for every file it makes, else why not. Nothing that exists is ever written over,
    // since Sublime would merge a same-named file in User into someone's own theme; the one exception is a pair
    // this app made, which is replaced in place.
    public static string? Problem(SublimeInstall install, string name)
    {
        if (Replaceable(install, name)) return null;
        if ((ThemeWriter.Problem(install, ThemeKind.UiTheme, name) ?? ThemeWriter.Problem(install, ThemeKind.ColorScheme, name)) is { } problem)
            return problem;
        name = name.Trim();
        foreach (var area in Areas(install))
        {
            var file = $"{area} - {name}.sublime-settings";
            if (install.Named(file).Count > 0 || File.Exists(Path.Combine(install.UserFolder, file)))
                return $"{install.Name} already has settings for a theme called {name}.";
        }
        return null;
    }

    // A theme and scheme this app made earlier: both in User and nowhere else, both still holding base00-base0F,
    // and their settings files only in User too. Remaking it updates it to the current templates.
    public static bool Replaceable(SublimeInstall install, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        foreach (var file in new[] { name + ".sublime-theme", name + ".sublime-color-scheme" })
        {
            var found = install.Named(file);
            if (found is not [{ Origin: Origin.User } only]) return false;
            try
            {
                if (SublimeJson.ParseObject(only.ReadText())["variables"] is not JsonObject variables || !Palette.Keys.All(variables.ContainsKey))
                    return false;
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or IOException or UnauthorizedAccessException) { return false; }
        }
        return Areas(install).All(area => install.Named($"{area} - {name}.sublime-settings").All(r => r.Origin == Origin.User));
    }

    public static Made Create(SublimeInstall install, Palette palette, string name)
    {
        name = name.Trim();
        if (Problem(install, name) is { } problem) throw new IOException(problem);
        var made = new Made(name + ".sublime-theme", name + ".sublime-color-scheme");

        var scheme = Template("color-scheme.json", palette);
        scheme["name"] = name;
        scheme["author"] = palette.Author;
        // Base16 doesn't promise base08 is red or base0B green (Tokyo Night's base08 is lavender),
        // so diffs use whichever accent really is.
        var variables = (JsonObject)scheme["variables"]!;
        variables["diff_red"] = $"var({Nearest(palette, 0, "base08")})";
        variables["diff_green"] = $"var({Nearest(palette, 120, "base0B")})";
        variables["diff_blue"] = $"var({Nearest(palette, 215, "base0D")})";
        variables["diff_purple"] = $"var({Nearest(palette, 280, "base0E")})";
        // Text on a diff line is nudged away from the background, as Sublime's own schemes do.
        foreach (var rule in ((JsonArray)scheme["rules"]!).OfType<JsonObject>().Where(r => r.ContainsKey("foreground_adjust")))
        {
            // The stronger highlight on changed characters needs a bigger nudge.
            var step = rule["scope"]!.GetValue<string>().Contains(".char") ? 12 : 8;
            rule["foreground_adjust"] = palette.Dark ? $"l(+ {step}%)" : $"l(- {step}%)";
        }
        JsonObject theme;
        if (install.Product == SublimeProduct.Merge)
        {
            theme = Template(palette.Dark ? "merge-dark-theme.json" : "merge-light-theme.json", palette);
            var own = (JsonObject)theme["variables"]!;
            own["red"] = $"var({Nearest(palette, 0, "base08")})";
            own["green"] = $"var({Nearest(palette, 120, "base0B")})";
        }
        else
        {
            theme = Template("text-theme.json", palette);
            theme["extends"] = palette.Dark ? "Default Dark.sublime-theme" : "Default.sublime-theme";
        }

        ThemeWriter.Write(install, Path.Combine(install.UserFolder, made.Scheme), SublimeJson.Write(scheme));
        ThemeWriter.Write(install, Path.Combine(install.UserFolder, made.Theme), SublimeJson.Write(theme));
        // Code, diffs and input boxes all use the new scheme.
        foreach (var area in Areas(install))
            ThemeWriter.Write(install, Path.Combine(install.UserFolder, $"{area} - {name}.sublime-settings"),
                SublimeJson.Write(new JsonObject { ["color_scheme"] = made.Scheme }));
        install.Refresh();
        return made;
    }

    // Switches to the pair. Merge reads the scheme from the theme's settings files; Text needs telling.
    public static void Use(SublimeInstall install, Made made)
    {
        var preferences = Path.Combine(install.UserFolder, "Preferences.sublime-settings");
        ThemeWriter.SetSetting(install, preferences, "theme", made.Theme);
        if (install.Product == SublimeProduct.Text) ThemeWriter.SetSetting(install, preferences, "color_scheme", made.Scheme);
        install.Refresh();
    }

    // The accent whose hue is closest to this one: the usual slot when it's near enough, else the best within 45°.
    internal static string Nearest(Palette palette, double hue, string usual)
    {
        static double Distance(double a, double b)
        {
            var d = Math.Abs(a - b) % 360;
            return d > 180 ? 360 - d : d;
        }
        double? Off(string key)
        {
            var (h, s, l) = ColorExpression.TryEvaluate(palette.Colors[key], _ => null, out var c, out _) ? c.ToHsl() : (0, 0, 0);
            return s >= 0.25 && l is >= 0.15 and <= 0.9 ? Distance(h, hue) : null;
        }
        if (Off(usual) <= 30) return usual;
        var best = Palette.Keys.Skip(8).Select(k => (Key: k, Off: Off(k))).Where(k => k.Off <= 45).OrderBy(k => k.Off).FirstOrDefault();
        return best.Key ?? usual;
    }

    private static JsonObject Template(string file, Palette palette)
    {
        using var stream = typeof(PaletteThemes).Assembly.GetManifestResourceStream(file)
            ?? throw new InvalidDataException($"The {file} template is missing.");
        using var reader = new StreamReader(stream);
        var json = SublimeJson.ParseObject(reader.ReadToEnd());
        var variables = (JsonObject)json["variables"]!;
        foreach (var key in Palette.Keys) variables[key] = palette.Colors[key];
        return json;
    }
}
