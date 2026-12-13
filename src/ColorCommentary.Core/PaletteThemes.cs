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
    // since Sublime would merge a same-named file in User into someone's own theme.
    public static string? Problem(SublimeInstall install, string name)
    {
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

    public static Made Create(SublimeInstall install, Palette palette, string name)
    {
        name = name.Trim();
        if (Problem(install, name) is { } problem) throw new IOException(problem);
        var made = new Made(name + ".sublime-theme", name + ".sublime-color-scheme");

        var scheme = Template("color-scheme.json", palette);
        scheme["name"] = name;
        scheme["author"] = palette.Author;
        JsonObject theme;
        if (install.Product == SublimeProduct.Merge) theme = Template(palette.Dark ? "merge-dark-theme.json" : "merge-light-theme.json", palette);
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
