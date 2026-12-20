using System.Text.Json;
using System.Text.Json.Nodes;

namespace ColorCommentary.Core;

// A shipped theme: its palette, color scheme, and its UI theme for Text and Merge.
public sealed record DefaultTheme(Palette Palette, JsonObject Scheme, JsonObject TextTheme, JsonObject MergeTheme)
{
    public string Name => Palette.Name;
    public string Author => Palette.Author;
    public bool Dark => Palette.Dark;
    public IReadOnlyDictionary<string, string> Colors => Palette.Colors;
}

// The default themes, one JSON file each in themes/. They are compiled in for normal builds;
// a build running straight from the repository reads the files, so dev changes can be saved back.
public static class DefaultThemes
{
    public const string PackageName = "ColorCommentary";
    private static readonly Lazy<IReadOnlyList<DefaultTheme>> Embedded = new(LoadEmbeddedCore);
    public static IReadOnlyList<DefaultTheme> All => Embedded.Value;

    // True when the name belongs to a default theme, whatever the case.
    public static bool IsReservedName(string name) =>
        All.Any(t => string.Equals(t.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    // Null when the name will do for every file it makes, else why not. Nothing that exists is ever written over,
    // since Sublime would merge a same-named file in User into someone's own theme; the one exception is a pair
    // this app made, which is replaced in place.
    public static string? Problem(SublimeInstall install, string name)
    {
        name = name.Trim();
        if (IsReservedName(name)) return $"{name} is one of the default themes. Choose another name.";
        if (Replaceable(install, name)) return null;
        if ((ThemeWriter.Problem(install, ThemeKind.UiTheme, name) ?? ThemeWriter.Problem(install, ThemeKind.ColorScheme, name)) is { } problem)
            return problem;
        foreach (var area in Areas(install))
        {
            var file = $"{area} - {name}.sublime-settings";
            if (install.Named(file).Count > 0 || File.Exists(Path.Combine(install.UserFolder, file)))
                return $"{install.Name} already has settings for a theme called {name}.";
        }
        return null;
    }

    // A theme and scheme this app made earlier: both in User and nowhere else, both still holding base00-base0F,
    // and their settings files only in User too. Remaking it updates it to the current defaults.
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
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return false; }
        }
        return Areas(install).All(area => install.Named($"{area} - {name}.sublime-settings").All(r => r.Origin == Origin.User));
    }

    public static List<DefaultTheme> ParseFolder(string folder)
    {
        var themes = Directory.GetFiles(folder, "*.json").Select(file =>
        {
            try { return Parse(File.ReadAllText(file)); }
            catch (Exception e) when (e is not InvalidDataException and not IOException and not UnauthorizedAccessException)
            { throw new InvalidDataException($"{Path.GetFileName(file)} isn't a default theme: {e.Message}", e); }
        }).ToList();
        if (themes.Count == 0) throw new InvalidDataException($"No default themes in {folder}.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var theme in themes)
            if (!names.Add(theme.Name)) throw new InvalidDataException($"There are two default themes called {theme.Name}.");
        return [.. themes.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static DefaultTheme Parse(string json)
    {
        var root = SublimeJson.ParseObject(json);
        var name = Text(root["name"])?.Trim() ?? "";
        if (name.Length == 0) throw new InvalidDataException("A default theme needs a name.");
        if (name.Length > 100 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.'))
            throw new InvalidDataException($"{name} can't be used as a file name.");
        var variant = Text(root["variant"]);
        if (variant is not ("dark" or "light")) throw new InvalidDataException($"{name} needs a variant of dark or light.");
        var colors = new Dictionary<string, string>();
        foreach (var key in Palette.Keys)
        {
            var value = root["colors"] is JsonObject palette ? Text(palette[key]) : null;
            if (!IsHex(value)) throw new InvalidDataException($"{name} needs {key} as #RRGGBB.");
            colors[key] = value!;
        }
        JsonObject Part(string key, string label) =>
            root[key] is JsonObject part ? (JsonObject)part.DeepClone() : throw new InvalidDataException($"{name} has no {label}.");
        var author = Text(root["author"]) ?? "";
        return new DefaultTheme(new Palette(name, author, variant == "dark", colors),
            Part("scheme", "color scheme"), Part("text", "Text theme"), Part("merge", "Merge theme"));
    }

    // The defaults in the repository this build is running from, or null for published copies and test runners.
    public static string? FindFolder(string appDirectory)
    {
        var start = Path.GetFullPath(appDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, "ColorCommentary.slnx"))) continue;
            var themes = Path.Combine(dir.FullName, "themes");
            var appBin = Path.Combine(dir.FullName, "src", "ColorCommentary", "bin") + Path.DirectorySeparatorChar;
            return Directory.Exists(themes) && start.StartsWith(appBin, StringComparison.OrdinalIgnoreCase) ? themes : null;
        }
        return null;
    }

    public static IReadOnlyList<DefaultTheme> Load(string? folder) =>
        folder == null ? All : ParseFolder(folder);

    // Writes the default themes into the app's own Sublime package, where Sublime can load them.
    public static void Materialize(SublimeInstall install, IReadOnlyList<DefaultTheme> themes)
    {
        var folder = Path.Combine(install.PackagesFolder, PackageName);
        Directory.CreateDirectory(folder);
        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var theme in themes)
        {
            var scheme = (JsonObject)theme.Scheme.DeepClone();
            scheme["name"] = theme.Name;
            scheme["author"] = theme.Author;
            var schemeFile = theme.Name + ".sublime-color-scheme";
            expected.Add(schemeFile);
            WriteIfChanged(Path.Combine(folder, schemeFile), SublimeJson.Write(scheme));
            var ui = (JsonObject)(install.Product == SublimeProduct.Merge ? theme.MergeTheme : theme.TextTheme).DeepClone();
            var themeFile = theme.Name + ".sublime-theme";
            expected.Add(themeFile);
            WriteIfChanged(Path.Combine(folder, themeFile), SublimeJson.Write(ui));
            foreach (var area in Areas(install))
            {
                var settingsFile = $"{area} - {theme.Name}.sublime-settings";
                expected.Add(settingsFile);
                WriteIfChanged(Path.Combine(folder, settingsFile),
                    SublimeJson.Write(new JsonObject { ["color_scheme"] = schemeFile }));
            }
        }
        // Drop themes a previous version shipped that are no longer defaults.
        foreach (var file in Directory.GetFiles(folder))
        {
            var name = Path.GetFileName(file);
            if (!expected.Contains(name) && (name.EndsWith(".sublime-theme", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".sublime-color-scheme", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".sublime-settings", StringComparison.OrdinalIgnoreCase)))
                File.Delete(file);
        }
        install.Refresh();
    }

    // Copies in User named after a default would be merged over it by Sublime, so they're moved out to backup.
    // Older versions made these. Returns how many files were moved.
    public static int MoveUserCopies(SublimeInstall install, IReadOnlyList<DefaultTheme> themes, string backup)
    {
        if (!Directory.Exists(install.UserFolder)) return 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var theme in themes)
        {
            names.Add(theme.Name + ".sublime-theme");
            names.Add(theme.Name + ".sublime-color-scheme");
            foreach (var area in Areas(install)) names.Add($"{area} - {theme.Name}.sublime-settings");
        }
        var moved = 0;
        foreach (var file in Directory.GetFiles(install.UserFolder))
        {
            var name = Path.GetFileName(file);
            if (!names.Contains(name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name)) continue;
            Directory.CreateDirectory(backup);
            File.Move(file, Path.Combine(backup, name), overwrite: true);
            moved++;
        }
        if (moved > 0) install.Refresh();
        return moved;
    }

    public sealed record Made(string Theme, string Scheme);

    public static Made Create(SublimeInstall install, DefaultTheme theme, string name)
    {
        name = name.Trim();
        if (Problem(install, name) is { } problem) throw new IOException(problem);
        var made = new Made(name + ".sublime-theme", name + ".sublime-color-scheme");
        var scheme = (JsonObject)theme.Scheme.DeepClone();
        scheme["name"] = name;
        scheme["author"] = theme.Author;
        var ui = (JsonObject)(install.Product == SublimeProduct.Merge ? theme.MergeTheme : theme.TextTheme).DeepClone();
        ThemeWriter.Write(install, Path.Combine(install.UserFolder, made.Scheme), SublimeJson.Write(scheme));
        ThemeWriter.Write(install, Path.Combine(install.UserFolder, made.Theme), SublimeJson.Write(ui));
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

    public static bool IsDefaultSource(Resource resource) =>
        resource.Origin == Origin.Package && resource.Package.Equals(PackageName, StringComparison.OrdinalIgnoreCase);

    public static bool IsDefault(ThemeDocument document) => document.Sources.Any(IsDefaultSource);

    // Saves the edits to a default theme back into its own JSON file in the repository.
    public static string Save(ThemeDocument document, string folder)
    {
        if (!IsDefault(document)) throw new InvalidOperationException($"{document.DisplayName} isn't a default theme.");
        var rootFolder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        // The file holding this theme, whatever it's called; failing that, a fresh one from the copy built into the app.
        JsonObject? root = null;
        var path = "";
        foreach (var file in Directory.GetFiles(rootFolder, "*.json"))
        {
            try
            {
                var json = SublimeJson.ParseObject(File.ReadAllText(file));
                if (!string.Equals(Text(json["name"])?.Trim(), document.DisplayName, StringComparison.OrdinalIgnoreCase)) continue;
                (root, path) = (json, file);
                break;
            }
            catch (JsonException) { }
        }
        if (root == null)
        {
            var shipped = All.FirstOrDefault(t => string.Equals(t.Name, document.DisplayName, StringComparison.OrdinalIgnoreCase))
                ?? throw new IOException($"No file in {folder} holds {document.DisplayName}, and the app has no copy of it.");
            path = Path.GetFullPath(Path.Combine(rootFolder, shipped.Name + ".json"));
            if (!path.StartsWith(rootFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"{shipped.Name} can't be saved outside the themes folder.");
            root = new JsonObject
            {
                ["name"] = shipped.Name, ["author"] = shipped.Author, ["variant"] = shipped.Dark ? "dark" : "light",
                ["colors"] = new JsonObject(shipped.Colors.Select(c => KeyValuePair.Create(c.Key, (JsonNode?)c.Value))),
                ["scheme"] = shipped.Scheme.DeepClone(), ["text"] = shipped.TextTheme.DeepClone(), ["merge"] = shipped.MergeTheme.DeepClone()
            };
        }
        var partName = document.Kind == ThemeKind.ColorScheme ? "scheme"
            : document.Install.Product == SublimeProduct.Merge ? "merge" : "text";
        if (root[partName] is not JsonObject part) throw new IOException($"{document.DisplayName}.json has no {partName} theme.");
        if (root["colors"] is not JsonObject colors) throw new IOException($"{document.DisplayName}.json has no colors.");
        var checkedRules = new HashSet<int>();
        foreach (var entry in document.Entries.Where(e => e.Changed && !e.Unset))
        {
            if (entry.Section == Section.Variables)
            {
                if (Palette.Keys.Contains(entry.Key))
                {
                    if (!IsHex(entry.Expression))
                        throw new IOException($"{entry.Key} in a default theme has to be a #RRGGBB color.");
                    colors[entry.Key] = entry.Expression;
                    foreach (var name in new[] { "scheme", "text", "merge" })
                        if ((root[name] as JsonObject)?["variables"] is JsonObject variables) variables[entry.Key] = entry.Expression;
                    continue;
                }
                if (part["variables"] is not JsonObject own)
                {
                    own = [];
                    part["variables"] = own;
                }
                own[entry.Key] = entry.Expression;
                if (entry.Placeholder && document.Kind == ThemeKind.UiTheme) Placeholders.AddRules(part, entry.Key);
            }
            else if (entry.Section == Section.Globals)
            {
                if (part["globals"] is not JsonObject own)
                {
                    own = [];
                    part["globals"] = own;
                }
                own[entry.Key] = entry.Expression;
            }
            else
            {
                if (part["rules"] is not JsonArray rules || entry.Rule < 0 || entry.Rule >= rules.Count || rules[entry.Rule] is not JsonObject rule)
                    throw new IOException($"{document.DisplayName}.json changed since it was opened.");
                if (!checkedRules.Contains(entry.Rule))
                {
                    if (entry.Rule >= document.Rules.Count || !JsonNode.DeepEquals(rule, document.Rules[entry.Rule]))
                        throw new IOException($"{document.DisplayName}.json changed since it was opened.");
                    checkedRules.Add(entry.Rule);
                }
                rule[entry.Key] = entry.Expression;
            }
        }
        AtomicFile.WriteAllText(path, SublimeJson.Write(root));
        return path;
    }

    private static string[] Areas(SublimeInstall install) =>
        install.Product == SublimeProduct.Merge ? [.. ThemeWriter.MergeAreas, "Widget"] : ["Widget"];

    private static IReadOnlyList<DefaultTheme> LoadEmbeddedCore()
    {
        var assembly = typeof(DefaultThemes).Assembly;
        var themes = new List<DefaultTheme>();
        foreach (var resource in assembly.GetManifestResourceNames()
                     .Where(n => n.StartsWith("themes/", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidDataException($"The {resource} default theme is missing.");
            using var reader = new StreamReader(stream);
            themes.Add(Parse(reader.ReadToEnd()));
        }
        if (themes.Count == 0) throw new InvalidDataException("The app's default themes are missing.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var theme in themes)
            if (!names.Add(theme.Name)) throw new InvalidDataException($"There are two default themes called {theme.Name}.");
        return [.. themes.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static void WriteIfChanged(string path, string text)
    {
        if (File.Exists(path) && File.ReadAllText(path) == text) return;
        AtomicFile.WriteAllText(path, text);
    }

    private static bool IsHex(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value[1..].All(Uri.IsHexDigit);

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
