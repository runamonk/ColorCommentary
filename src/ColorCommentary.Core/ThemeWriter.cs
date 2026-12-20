using System.Text.Json;
using System.Text.Json.Nodes;

namespace ColorCommentary.Core;

// Everything it writes goes in Packages\User; built-in and installed packages are never touched.
// Files it changes get a .bak copy of how they were first.
public static class ThemeWriter
{
    // Sublime Merge reads a theme's color schemes from these, named "<area> - <theme>.sublime-settings".
    internal static readonly string[] MergeAreas = ["Commit Message", "Commit Message (Read Only)", "Diff", "File Mode", "Git Output"];

    public static string Extension(ThemeKind kind) => kind == ThemeKind.UiTheme ? ".sublime-theme" : ".sublime-color-scheme";

    // Null when the name will do as a file name, else why not.
    public static string? Problem(SublimeInstall install, ThemeKind kind, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return "Give it a name.";
        if (name.Length > 100) return "That name is too long.";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.')) return "A name can't contain \\ / : * ? \" < > | or end with a dot.";
        if (DefaultThemes.IsReservedName(name)) return $"{name} is one of the default themes. Choose another name.";
        if (install.Named(name + Extension(kind)).Count > 0 || File.Exists(Path.Combine(install.UserFolder, name + Extension(kind))))
            return $"{install.Name} already has one called {name}.";
        return null;
    }

    // Writes the edits into the theme's own file in User. Only for documents that are IsYours.
    public static string Save(ThemeDocument document)
    {
        if (!document.IsYours) throw new InvalidOperationException("Only themes in Packages\\User are saved in place.");
        // A rule goes back into the file it came from; variables and globals into the last file, which wins.
        var files = new Dictionary<int, JsonObject>();
        JsonObject File(int source)
        {
            if (files.TryGetValue(source, out var json)) return json;
            var path = document.Sources[source].Source;
            json = SublimeJson.ParseObject(System.IO.File.ReadAllText(path));
            if (document.SourceRuleCounts is { } counts && ((json["rules"] as JsonArray)?.Count ?? 0) != counts[source])
                throw new IOException($"{Path.GetFileName(path)} changed since it was opened. Reload (F5) and make the change again.");
            return files[source] = json;
        }
        var last = File(document.Sources.Count - 1);
        foreach (var entry in document.Entries.Where(e => e.Changed))
        {
            if (entry.Section == Section.Rules)
            {
                var (source, index) = document.RuleSources[entry.Rule];
                // The rule must still be the one that was opened, not just one at the same place.
                if (File(source)["rules"] is not JsonArray rules || rules[index] is not JsonObject rule || !JsonNode.DeepEquals(rule, document.Rules[entry.Rule]))
                    throw new IOException($"{Path.GetFileName(document.Sources[source].Source)} changed since it was opened. Reload (F5) and make the change again.");
                rule[entry.Key] = entry.Expression;
            }
            else
            {
                Child(last, entry.Section == Section.Globals ? "globals" : "variables")[entry.Key] = entry.Expression;
                // A Merge variable its theme never used needs its rule to do anything.
                if (entry.Placeholder && document.Kind == ThemeKind.UiTheme) Placeholders.AddRules(last, entry.Key);
            }
        }
        foreach (var (source, json) in files) Write(document.Install, document.Sources[source].Source, SublimeJson.Write(json));
        document.Install.Refresh();
        return document.Sources[^1].Source;
    }

    // A new theme in User. A UI theme extends the one it came from, holding only what changed;
    // a color scheme can't extend, so it's a full copy. Returns the new file name.
    public static string SaveAs(ThemeDocument document, string name)
    {
        name = name.Trim();
        var install = document.Install;
        if (Problem(install, document.Kind, name) is { } problem) throw new IOException(problem);
        var fileName = name + Extension(document.Kind);
        JsonObject json;
        if (document.Kind == ThemeKind.UiTheme)
        {
            // A copy of one of yours extends what that one extends, so they don't pile up in a chain.
            var copyOwn = document.IsYours && document.Extends != null;
            // Your own copy keeps everything its files set, numbers and options included, not just colors.
            var variables = new JsonObject();
            var rules = new JsonArray();
            if (copyOwn)
                foreach (var source in document.Sources)
                {
                    var own = SublimeJson.ParseObject(source.ReadText());
                    if (own["variables"] is JsonObject values)
                        foreach (var (key, value) in values) variables[key] = value?.DeepClone();
                    if (own["rules"] is JsonArray more)
                        foreach (var rule in more) rules.Add(rule?.DeepClone());
                }
            foreach (var entry in document.Entries.Where(e => !e.Unset && (copyOwn ? !e.Inherited || e.Changed : e.Changed)))
                variables[entry.Key] = entry.Expression;
            json = new JsonObject { ["extends"] = copyOwn ? document.Extends : document.FileName, ["variables"] = variables, ["rules"] = rules };
            foreach (var entry in document.Entries.Where(e => e.Placeholder && !e.Unset)) Placeholders.AddRules(json, entry.Key);
            CopyAreaSettings(install, document.DisplayName, name);
        }
        else
        {
            var variables = (JsonObject)document.RawVariables.DeepClone();
            var globals = (JsonObject)document.RawGlobals.DeepClone();
            var rules = (JsonArray)document.Rules.DeepClone();
            foreach (var entry in document.Entries.Where(e => !e.Unset))
            {
                if (entry.Section == Section.Variables) variables[entry.Key] = entry.Expression;
                else if (entry.Section == Section.Globals) globals[entry.Key] = entry.Expression;
                else ((JsonObject)rules[entry.Rule]!)[entry.Key] = entry.Expression;
            }
            json = new JsonObject { ["name"] = name, ["variables"] = variables, ["globals"] = globals, ["rules"] = rules };
        }
        var target = Path.Combine(install.UserFolder, fileName);
        if (File.Exists(target)) throw new IOException($"{install.Name} already has one called {name}.");
        Write(install, target, SublimeJson.Write(json));
        install.Refresh();
        return fileName;
    }

    // Merge picks a theme's color schemes by its name, so a new theme gets copies of its parent's.
    private static void CopyAreaSettings(SublimeInstall install, string from, string to)
    {
        var suffix = $" - {from}.sublime-settings";
        foreach (var group in install.Resources.Where(r => r.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                     .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
        {
            var area = group.Key[..^suffix.Length];
            var target = Path.Combine(install.UserFolder, $"{area} - {to}.sublime-settings");
            if (File.Exists(target)) continue;
            var merged = new JsonObject();
            foreach (var resource in group)
                foreach (var (key, value) in SublimeJson.ParseObject(resource.ReadText())) merged[key] = value?.DeepClone();
            Write(install, target, SublimeJson.Write(merged));
        }
    }

    // Makes the program use this theme or scheme. Sublime notices the change straight away.
    public static void Use(ThemeDocument document)
    {
        var install = document.Install;
        var preferences = Path.Combine(install.UserFolder, "Preferences.sublime-settings");
        if (document.Kind == ThemeKind.UiTheme)
        {
            SetSetting(install, preferences, "theme", document.FileName);
            // Text keeps its scheme separately, so a default theme brings its own scheme along.
            var scheme = document.DisplayName + ".sublime-color-scheme";
            if (install.Product == SublimeProduct.Text && DefaultThemes.IsDefault(document) && install.Named(scheme).Count > 0)
                SetSetting(install, preferences, "color_scheme", scheme);
        }
        else if (install.Product == SublimeProduct.Text) SetSetting(install, preferences, "color_scheme", document.FileName);
        else
        {
            // Merge takes color schemes from the theme's area settings.
            var theme = Path.GetFileNameWithoutExtension(CurrentTheme(install));
            foreach (var area in SchemeAreas(install, theme))
                SetSetting(install, Path.Combine(install.UserFolder, $"{area} - {theme}.sublime-settings"), "color_scheme", document.FileName);
        }
        install.Refresh();
    }

    private static IEnumerable<string> SchemeAreas(SublimeInstall install, string theme)
    {
        var suffix = $" - {theme}.sublime-settings";
        var areas = install.Resources.Select(r => r.Name).Where(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            .Select(n => n[..^suffix.Length]).Where(a => MergeAreas.Contains(a, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return areas.Count > 0 ? areas : MergeAreas;
    }

    // A setting from every file of that name, the last one winning, as in Sublime.
    public static string? Setting(SublimeInstall install, string fileName, string key)
    {
        string? value = null;
        foreach (var resource in install.Named(fileName))
        {
            try { value = SublimeJson.ReadString(resource.ReadText(), key) ?? value; }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        return value;
    }

    public static string CurrentTheme(SublimeInstall install)
    {
        var theme = Setting(install, "Preferences.sublime-settings", "theme");
        if (theme == "auto") theme = Setting(install, "Preferences.sublime-settings", "dark_theme");
        return FileNameOf(theme) ?? (install.Product == SublimeProduct.Merge ? "Merge Dark.sublime-theme" : "Default Dark.sublime-theme");
    }

    // The scheme the program shows next to this theme: Text's own setting, or Merge's area settings for the theme.
    public static string? SchemeFor(SublimeInstall install, string themeFileName)
    {
        string? scheme = null;
        if (install.Product == SublimeProduct.Text)
        {
            scheme = Setting(install, "Preferences.sublime-settings", "color_scheme");
            if (scheme == "auto") scheme = Setting(install, "Preferences.sublime-settings", "dark_color_scheme");
        }
        else
        {
            var theme = Path.GetFileNameWithoutExtension(themeFileName);
            foreach (var area in new[] { "Diff", "File Mode", "Commit Message" })
                if ((scheme = Setting(install, $"{area} - {theme}.sublime-settings", "color_scheme")) != null) break;
        }
        scheme = FileNameOf(scheme);
        return scheme != null && install.Named(scheme).Count > 0 ? scheme : null;
    }

    // Settings name files as Packages/X/Name.ext, X/Name.ext or just Name.ext; Sublime finds them by name.
    private static string? FileNameOf(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : Path.GetFileName(value.Replace('\\', '/'));

    // Changes one top-level setting in place, keeping the file's comments and layout.
    public static void SetSetting(SublimeInstall install, string path, string key, string value)
    {
        var quoted = JsonSerializer.Serialize(value);
        if (!File.Exists(path))
        {
            Write(install, path, $"{{\n\t{JsonSerializer.Serialize(key)}: {quoted},\n}}\n");
            return;
        }
        var text = File.ReadAllText(path);
        var name = Path.GetFileName(path);
        try { using var _ = JsonDocument.Parse(text, SublimeJson.Options); }
        catch (JsonException e) { throw new IOException($"{name} isn't valid, so it wasn't changed: {e.Message}"); }
        var (brace, properties) = TopLevel(text) ?? throw new IOException($"{name} isn't a settings file.");
        var last = properties.LastOrDefault(p => p.Key == key);
        text = last.Key != null ? text[..last.Start] + quoted + text[last.End..]
            : text[..(brace + 1)] + $"\n\t{JsonSerializer.Serialize(key)}: {quoted}," + text[(brace + 1)..];
        try { using var _ = JsonDocument.Parse(text, SublimeJson.Options); }
        catch (JsonException e) { throw new IOException($"{name} couldn't be changed safely: {e.Message}"); }
        if (SublimeJson.ReadString(text, key) != value) throw new IOException($"{name} couldn't be changed safely.");
        Write(install, path, text);
    }

    // The root's opening brace, and where each top-level key's value starts and ends. Only for valid files.
    private static (int Brace, List<(string Key, int Start, int End)> Properties)? TopLevel(string text)
    {
        var found = new List<(string, int, int)>();
        var brace = Trivia(text, 0);
        if (brace >= text.Length || text[brace] != '{') return null;
        var i = Trivia(text, brace + 1);
        while (i < text.Length && text[i] != '}')
        {
            if (text[i] != '"') return null;
            var keyEnd = ValueEnd(text, i);
            var key = JsonSerializer.Deserialize<string>(text[i..keyEnd])!;
            var colon = Trivia(text, keyEnd);
            if (colon >= text.Length || text[colon] != ':') return null;
            var valueStart = Trivia(text, colon + 1);
            var valueEnd = ValueEnd(text, valueStart);
            found.Add((key, valueStart, valueEnd));
            i = Trivia(text, valueEnd);
            if (i < text.Length && text[i] == ',') i = Trivia(text, i + 1);
        }
        return (brace, found);
    }

    // Past spaces and comments.
    private static int Trivia(string text, int i)
    {
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i])) i++;
            else if (text.AsSpan(i).StartsWith("//"))
            {
                var end = text.IndexOfAny(['\n', '\r'], i);
                i = end < 0 ? text.Length : end + 1;
            }
            else if (text.AsSpan(i).StartsWith("/*"))
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 2;
            }
            else break;
        }
        return i;
    }

    // Just past the JSON value that starts at i.
    private static int ValueEnd(string text, int i)
    {
        if (i >= text.Length) return i;
        if (text[i] == '"')
        {
            for (var j = i + 1; j < text.Length; j++)
            {
                if (text[j] == '\\') j++;
                else if (text[j] == '"') return j + 1;
            }
            return text.Length;
        }
        if (text[i] is '{' or '[')
        {
            var depth = 0;
            var j = i;
            while (j < text.Length)
            {
                var c = text[j];
                if (c == '"') { j = ValueEnd(text, j); continue; }
                if (c == '/' && j + 1 < text.Length && text[j + 1] is '/' or '*') { j = Trivia(text, j); continue; }
                if (c is '{' or '[') depth++;
                else if (c is '}' or ']' && --depth == 0) return j + 1;
                j++;
            }
            return text.Length;
        }
        var k = i;
        while (k < text.Length && !char.IsWhiteSpace(text[k]) && text[k] is not (',' or '}' or ']' or '/')) k++;
        return k;
    }

    private static JsonObject Child(JsonObject json, string key)
    {
        if (json[key] is JsonObject child) return child;
        child = [];
        json[key] = child;
        return child;
    }

    // Only ever inside User, and never through a link. The first time a file is changed, its old self
    // is kept beside it as .bak.
    internal static void Write(SublimeInstall install, string path, string text)
    {
        var user = Path.TrimEndingDirectorySeparator(Path.GetFullPath(install.UserFolder));
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(user + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"{Path.GetFileName(path)} isn't in the User folder, so it isn't changed.");
        for (var folder = Path.GetDirectoryName(full); folder != null && folder.Length > user.Length; folder = Path.GetDirectoryName(folder))
            if (Directory.Exists(folder) && File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"{Path.GetFileName(folder)} is a link, so nothing in it is changed.");
        if (File.Exists(full) && new FileInfo(full).LinkTarget != null)
            throw new IOException($"{Path.GetFileName(path)} is a link, so it isn't changed.");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        if (File.Exists(path) && !File.Exists(path + ".bak")) File.Copy(path, path + ".bak");
        AtomicFile.WriteAllText(path, text);
    }
}
