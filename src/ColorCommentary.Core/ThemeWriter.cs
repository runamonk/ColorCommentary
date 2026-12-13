using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ColorCommentary.Core;

// Everything it writes goes in Packages\User; built-in and installed packages are never touched.
// Files it changes get a .bak copy of how they were first.
public static class ThemeWriter
{
    // Sublime Merge reads a theme's color schemes from these, named "<area> - <theme>.sublime-settings".
    private static readonly string[] MergeAreas = ["Commit Message", "Commit Message (Read Only)", "Diff", "File Mode", "Git Output"];

    public static string Extension(ThemeKind kind) => kind == ThemeKind.UiTheme ? ".sublime-theme" : ".sublime-color-scheme";

    // Null when the name will do as a file name, else why not.
    public static string? Problem(SublimeInstall install, ThemeKind kind, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return "Give it a name.";
        if (name.Length > 100) return "That name is too long.";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.')) return "A name can't contain \\ / : * ? \" < > | or end with a dot.";
        if (install.Named(name + Extension(kind)).Count > 0) return $"{install.Name} already has one called {name}.";
        return null;
    }

    // Writes the edits into the theme's own file in User. Only for documents that are IsYours.
    public static string Save(ThemeDocument document)
    {
        if (!document.IsYours) throw new InvalidOperationException("Only themes in Packages\\User are saved in place.");
        var path = document.Sources[^1].Source;
        var json = SublimeJson.ParseObject(File.ReadAllText(path));
        foreach (var entry in document.Entries.Where(e => e.Changed))
        {
            if (entry.Section == Section.Rules)
            {
                if (json["rules"] is JsonArray rules && entry.Rule < rules.Count && rules[entry.Rule] is JsonObject rule)
                    rule[entry.Key] = entry.Expression;
            }
            else Child(json, entry.Section == Section.Globals ? "globals" : "variables")[entry.Key] = entry.Expression;
        }
        Write(path, SublimeJson.Write(json));
        document.Install.Refresh();
        return path;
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
            var variables = new JsonObject();
            foreach (var entry in document.Entries.Where(e => copyOwn ? !e.Inherited || e.Changed : e.Changed))
                variables[entry.Key] = entry.Expression;
            var rules = copyOwn && SublimeJson.ParseObject(document.Sources[^1].ReadText())["rules"] is JsonArray own ? own.DeepClone() : new JsonArray();
            json = new JsonObject { ["extends"] = copyOwn ? document.Extends : document.FileName, ["variables"] = variables, ["rules"] = rules };
            CopyAreaSettings(install, document.DisplayName, name);
        }
        else
        {
            var variables = (JsonObject)document.RawVariables.DeepClone();
            var globals = (JsonObject)document.RawGlobals.DeepClone();
            var rules = (JsonArray)document.Rules.DeepClone();
            foreach (var entry in document.Entries)
            {
                if (entry.Section == Section.Variables) variables[entry.Key] = entry.Expression;
                else if (entry.Section == Section.Globals) globals[entry.Key] = entry.Expression;
                else ((JsonObject)rules[entry.Rule]!)[entry.Key] = entry.Expression;
            }
            json = new JsonObject { ["name"] = name, ["variables"] = variables, ["globals"] = globals, ["rules"] = rules };
        }
        Write(Path.Combine(install.UserFolder, fileName), SublimeJson.Write(json));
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
            Write(target, SublimeJson.Write(merged));
        }
    }

    // Makes the program use this theme or scheme. Sublime notices the change straight away.
    public static void Use(ThemeDocument document)
    {
        var install = document.Install;
        var preferences = Path.Combine(install.UserFolder, "Preferences.sublime-settings");
        if (document.Kind == ThemeKind.UiTheme) SetSetting(preferences, "theme", document.FileName);
        else if (install.Product == SublimeProduct.Text) SetSetting(preferences, "color_scheme", document.FileName);
        else
        {
            // Merge takes color schemes from the theme's area settings.
            var theme = Path.GetFileNameWithoutExtension(CurrentTheme(install));
            foreach (var area in SchemeAreas(install, theme))
                SetSetting(Path.Combine(install.UserFolder, $"{area} - {theme}.sublime-settings"), "color_scheme", document.FileName);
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
            catch (Exception e) when (e is JsonException or IOException) { }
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

    // Changes one setting in place, keeping the file's comments and layout.
    public static void SetSetting(string path, string key, string value)
    {
        var quoted = JsonSerializer.Serialize(value);
        if (!File.Exists(path))
        {
            Write(path, $"{{\n\t\"{key}\": {quoted},\n}}\n");
            return;
        }
        var text = File.ReadAllText(path);
        var setting = new Regex("\"" + Regex.Escape(key) + "\"\\s*:\\s*(\"(?:[^\"\\\\]|\\\\.)*\"|null|true|false|-?[0-9.]+)");
        var last = setting.Matches(text).LastOrDefault(m => !Commented(text, m.Index));
        if (last != null) text = text[..last.Index] + $"\"{key}\": {quoted}" + text[(last.Index + last.Length)..];
        else
        {
            var brace = text.IndexOf('{');
            if (brace < 0) throw new IOException($"{Path.GetFileName(path)} isn't a settings file.");
            text = text[..(brace + 1)] + $"\n\t\"{key}\": {quoted}," + text[(brace + 1)..];
        }
        try { using var _ = JsonDocument.Parse(text, SublimeJson.Options); }
        catch (JsonException e) { throw new IOException($"{Path.GetFileName(path)} couldn't be changed safely: {e.Message}"); }
        Write(path, text);
    }

    private static bool Commented(string text, int index)
    {
        var line = text.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
        if (text.AsSpan(line, index - line).Contains("//", StringComparison.Ordinal)) return true;
        var open = text.LastIndexOf("/*", index, StringComparison.Ordinal);
        return open >= 0 && text.IndexOf("*/", open, StringComparison.Ordinal) is var close && (close < 0 || close > index);
    }

    private static JsonObject Child(JsonObject json, string key)
    {
        if (json[key] is JsonObject child) return child;
        child = [];
        json[key] = child;
        return child;
    }

    // The first time a file is changed, its old self is kept beside it as .bak.
    private static void Write(string path, string text)
    {
        if (File.Exists(path) && !File.Exists(path + ".bak")) File.Copy(path, path + ".bak");
        AtomicFile.WriteAllText(path, text);
    }
}
