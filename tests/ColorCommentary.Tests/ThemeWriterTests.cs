using System.Text.Json.Nodes;
using ColorCommentary.Core;

namespace ColorCommentary.Tests;

public class ThemeWriterTests
{
    private const string Theme = """{ "variables": { "bg": "#101010", "fg": "white" }, "rules": [] }""";

    [Fact]
    public void SavingAsANewThemeExtendsTheOriginalWithOnlyTheChanges()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge Dark.sublime-theme", Theme),
            ("Diff - Merge Dark.sublime-settings", """{ "color_scheme": "Mariana.sublime-color-scheme" }"""),
            ("Widget - Merge Dark.sublime-settings", """{ "color_scheme": "Widget.hidden-color-scheme" }"""));
        var doc = ThemeDocument.Load(t.Install, "Merge Dark.sublime-theme");
        doc.Entries.Single(e => e.Key == "fg").Expression = "#eeeeee";

        Assert.Equal("Mine.sublime-theme", ThemeWriter.SaveAs(doc, " Mine "));

        var saved = SublimeJson.ParseObject(File.ReadAllText(t.User("Mine.sublime-theme")));
        Assert.Equal("Merge Dark.sublime-theme", saved["extends"]!.GetValue<string>());
        Assert.Equal("""{"fg":"#eeeeee"}""", saved["variables"]!.ToJsonString());
        // Merge finds a theme's color schemes by its name, so those come along.
        Assert.Contains("Mariana", File.ReadAllText(t.User("Diff - Mine.sublime-settings")));
        Assert.True(File.Exists(t.User("Widget - Mine.sublime-settings")));
        var mine = ThemeDocument.Load(t.Install, "Mine.sublime-theme");
        Assert.True(mine.IsYours);
        Assert.Equal("#eeeeee", mine.Entries.Single(e => e.Key == "fg").Expression);
        Assert.Equal("Merge Dark.sublime-theme", mine.Extends);
    }

    [Fact]
    public void YourOwnThemeSavesInPlaceAndKeepsABackup()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge.sublime-theme", Theme));
        var path = t.Loose("User", "Mine.sublime-theme", """{ "extends": "Merge.sublime-theme", "variables": { "bg": "#000" }, "rules": [ { "class": "x" } ] }""");
        var doc = ThemeDocument.Load(t.Install, "Mine.sublime-theme");
        doc.Entries.Single(e => e.Key == "bg").Expression = "#111";
        doc.Entries.Single(e => e.Key == "fg").Expression = "#222";

        ThemeWriter.Save(doc);

        var saved = SublimeJson.ParseObject(File.ReadAllText(path));
        Assert.Equal("#111", saved["variables"]!["bg"]!.GetValue<string>());
        Assert.Equal("#222", saved["variables"]!["fg"]!.GetValue<string>());
        Assert.Single((JsonArray)saved["rules"]!);
        Assert.Contains("#000", File.ReadAllText(path + ".bak"));
    }

    [Fact]
    public void ACopyOfYourOwnThemeDoesNotChainOffIt()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge.sublime-theme", Theme));
        t.Loose("User", "Mine.sublime-theme", """{ "extends": "Merge.sublime-theme", "variables": { "bg": "#000" }, "rules": [] }""");
        var doc = ThemeDocument.Load(t.Install, "Mine.sublime-theme");
        ThemeWriter.SaveAs(doc, "Mine Too");
        var saved = SublimeJson.ParseObject(File.ReadAllText(t.User("Mine Too.sublime-theme")));
        Assert.Equal("Merge.sublime-theme", saved["extends"]!.GetValue<string>());
        Assert.Equal("#000", saved["variables"]!["bg"]!.GetValue<string>());
    }

    [Fact]
    public void ASchemeSavedAsNewIsAFullCopy()
    {
        using var t = new TestInstall();
        t.BuiltIn("Color Scheme - Default", ("Mariana.sublime-color-scheme", """
            { "variables": { "blue": "#6699cc" }, "globals": { "background": "#303841", "line_diff_width": 2 },
              "rules": [ { "scope": "comment", "foreground": "#a6acb9", "font_style": "italic" } ] }
            """));
        var doc = ThemeDocument.Load(t.Install, "Mariana.sublime-color-scheme");
        doc.Entries.Single(e => e.Section == Section.Rules).Expression = "var(blue)";
        ThemeWriter.SaveAs(doc, "Mariana Blue");
        var saved = SublimeJson.ParseObject(File.ReadAllText(t.User("Mariana Blue.sublime-color-scheme")));
        Assert.Equal("Mariana Blue", saved["name"]!.GetValue<string>());
        Assert.Equal(2, saved["globals"]!["line_diff_width"]!.GetValue<int>());
        Assert.Equal("var(blue)", saved["rules"]![0]!["foreground"]!.GetValue<string>());
        Assert.Equal("italic", saved["rules"]![0]!["font_style"]!.GetValue<string>());
    }

    [Fact]
    public void NamesThatClashOrCantBeFilesAreRefused()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge.sublime-theme", Theme));
        Assert.NotNull(ThemeWriter.Problem(t.Install, ThemeKind.UiTheme, "Merge"));
        Assert.NotNull(ThemeWriter.Problem(t.Install, ThemeKind.UiTheme, "a/b"));
        Assert.NotNull(ThemeWriter.Problem(t.Install, ThemeKind.UiTheme, "  "));
        Assert.NotNull(ThemeWriter.Problem(t.Install, ThemeKind.UiTheme, "nord"));
        Assert.NotNull(ThemeWriter.Problem(t.Install, ThemeKind.ColorScheme, "Nord"));
        Assert.Null(ThemeWriter.Problem(t.Install, ThemeKind.UiTheme, "Merge Pink"));
    }

    [Fact]
    public void ChangingASettingKeepsTheRestOfTheFile()
    {
        using var t = new TestInstall();
        var path = t.Loose("User", "Preferences.sublime-settings", """
            {
                // "theme": "Old.sublime-theme",
                "font_face": "Fira Code",
                "theme": "Dracula.sublime-theme",
                "hardware_acceleration": "opengl",
                "hardware_acceleration": "none",
            }
            """);
        ThemeWriter.SetSetting(t.Install, path, "theme", "Mine.sublime-theme");
        var text = File.ReadAllText(path);
        Assert.Contains("// \"theme\": \"Old.sublime-theme\"", text);
        Assert.Contains("\"theme\": \"Mine.sublime-theme\"", text);
        Assert.Contains("\"hardware_acceleration\": \"none\"", text);
        Assert.Equal("Mine.sublime-theme", SublimeJson.ReadString(text, "theme"));

        ThemeWriter.SetSetting(t.Install, path, "color_scheme", "Night.sublime-color-scheme");
        Assert.Equal("Night.sublime-color-scheme", SublimeJson.ReadString(File.ReadAllText(path), "color_scheme"));
        Assert.Contains("Dracula", File.ReadAllText(path + ".bak"));

        var fresh = t.User("New.sublime-settings");
        ThemeWriter.SetSetting(t.Install, fresh, "color_scheme", "X.sublime-color-scheme");
        Assert.Equal("X.sublime-color-scheme", SublimeJson.ReadString(File.ReadAllText(fresh), "color_scheme"));
    }

    [Fact]
    public void UsingASchemeInMergeSetsItForTheCurrentThemesAreas()
    {
        using var t = new TestInstall();
        t.BuiltIn("Default", ("Preferences.sublime-settings", """{ "theme": "Merge Dark.sublime-theme" }"""));
        t.BuiltIn("Theme - Merge", ("Merge Dark.sublime-theme", Theme),
            ("Diff - Merge Dark.sublime-settings", """{ "color_scheme": "Mariana.sublime-color-scheme" }"""),
            ("File Mode - Merge Dark.sublime-settings", """{ "color_scheme": "Mariana.sublime-color-scheme" }"""),
            ("Mariana.sublime-color-scheme", """{ "globals": { "background": "#303841" }, "rules": [] }"""));
        t.Loose("Scheme", "Night.sublime-color-scheme", """{ "globals": { "background": "#000" }, "rules": [] }""");
        Assert.Equal("Mariana.sublime-color-scheme", ThemeWriter.SchemeFor(t.Install, "Merge Dark.sublime-theme"));

        ThemeWriter.Use(ThemeDocument.Load(t.Install, "Night.sublime-color-scheme"));

        Assert.Equal("Night.sublime-color-scheme", ThemeWriter.SchemeFor(t.Install, "Merge Dark.sublime-theme"));
        Assert.True(File.Exists(t.User("File Mode - Merge Dark.sublime-settings")));
        Assert.False(File.Exists(t.User("Git Output - Merge Dark.sublime-settings")));

        ThemeWriter.Use(ThemeDocument.Load(t.Install, "Merge Dark.sublime-theme"));
        Assert.Equal("Merge Dark.sublime-theme", ThemeWriter.CurrentTheme(t.Install));
    }

    [Fact]
    public void OnlyTheTopLevelSettingIsChanged()
    {
        using var t = new TestInstall();
        var path = t.Loose("User", "Preferences.sublime-settings", """
            /* an example: { } */
            {
                "url": "https://example.org",
                "plugin": { "theme": "Plugin" },
                "theme": "Old.sublime-theme",
            }
            """);
        ThemeWriter.SetSetting(t.Install, path, "theme", "New.sublime-theme");
        var text = File.ReadAllText(path);
        Assert.Equal("New.sublime-theme", SublimeJson.ReadString(text, "theme"));
        Assert.Contains("\"plugin\": { \"theme\": \"Plugin\" }", text);
        Assert.Contains("/* an example: { } */", text);
        Assert.DoesNotContain("Old.sublime-theme", text);

        // Comments next to the value, and old Mac line endings, are left as they were.
        File.WriteAllText(path, "{// note\r\"theme\": /* keep */ \"Old\"}");
        ThemeWriter.SetSetting(t.Install, path, "theme", "New");
        Assert.Equal("{// note\r\"theme\": /* keep */ \"New\"}", File.ReadAllText(path));

        // A new file in a folder that isn't there yet.
        ThemeWriter.SetSetting(t.Install, t.User("New/Preferences.sublime-settings"), "theme", "X");
        Assert.Equal("X", SublimeJson.ReadString(File.ReadAllText(t.User("New/Preferences.sublime-settings")), "theme"));
    }

    [Fact]
    public void NothingIsWrittenOutsideUser()
    {
        using var t = new TestInstall();
        var elsewhere = t.Loose("Dracula", "Preferences.sublime-settings", """{ "theme": "x" }""");
        Assert.Throws<IOException>(() => ThemeWriter.SetSetting(t.Install, elsewhere, "theme", "y"));
        Assert.Contains("\"x\"", File.ReadAllText(elsewhere));
    }

    [Fact]
    public void TextWithDoubleSpacesSurvivesASave()
    {
        using var t = new TestInstall();
        t.Loose("User", "Mine.sublime-color-scheme", """
            { "name": "A  B", "globals": { "background": "#111111" }, "rules": [] }
            """);
        var doc = ThemeDocument.Load(t.Install, "Mine.sublime-color-scheme");
        doc.Entries.Single(e => e.Key == "background").Expression = "#222222";
        var path = ThemeWriter.Save(doc);
        var json = SublimeJson.ParseObject(File.ReadAllText(path));
        Assert.Equal("A  B", json["name"]!.GetValue<string>());
    }

    [Fact]
    public void ARuleIsSavedBackIntoItsOwnFile()
    {
        using var t = new TestInstall();
        var a = t.Loose("User", "A/Mine.sublime-color-scheme", """{ "rules": [ { "scope": "a", "foreground": "#111111" } ] }""");
        var b = t.Loose("User", "B/Mine.sublime-color-scheme", """{ "rules": [ { "scope": "b", "foreground": "#222222" } ] }""");
        var doc = ThemeDocument.Load(t.Install, "Mine.sublime-color-scheme");
        doc.Entries.Single(e => e.Expression == "#111111").Expression = "#AAAAAA";
        doc.Entries.Single(e => e.Expression == "#222222").Expression = "#BBBBBB";
        ThemeWriter.Save(doc);
        Assert.Contains("#AAAAAA", File.ReadAllText(a));
        Assert.Contains("#BBBBBB", File.ReadAllText(b));
        Assert.DoesNotContain("#AAAAAA", File.ReadAllText(b));

        // Changed on disk meanwhile: it says so rather than writing the wrong rule.
        doc = ThemeDocument.Load(t.Install, "Mine.sublime-color-scheme");
        File.WriteAllText(b, """{ "rules": [ { "scope": "new" }, { "scope": "b", "foreground": "#BBBBBB" } ] }""");
        doc.Entries.Single(e => e.Expression == "#BBBBBB").Expression = "#CCCCCC";
        Assert.Throws<IOException>(() => ThemeWriter.Save(doc));

        // Swapped round on disk: same count, but it still notices.
        File.WriteAllText(a, """{ "rules": [ { "scope": "a", "foreground": "#AAAAAA" }, { "scope": "a2", "foreground": "#999999" } ] }""");
        doc = ThemeDocument.Load(t.Install, "Mine.sublime-color-scheme");
        File.WriteAllText(a, """{ "rules": [ { "scope": "a2", "foreground": "#999999" }, { "scope": "a", "foreground": "#AAAAAA" } ] }""");
        doc.Entries.Single(e => e.Expression == "#AAAAAA").Expression = "#DDDDDD";
        Assert.Throws<IOException>(() => ThemeWriter.Save(doc));
    }

    [Fact]
    public void SaveAsNeverReplacesAFileThatAppeared()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge Dark.sublime-theme", Theme));
        var doc = ThemeDocument.Load(t.Install, "Merge Dark.sublime-theme");
        _ = t.Install.Resources;
        var mine = t.User("Mine.sublime-theme");
        Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
        File.WriteAllText(mine, "{}");
        Assert.Throws<IOException>(() => ThemeWriter.SaveAs(doc, "Mine"));
        Assert.Equal("{}", File.ReadAllText(mine));
    }

    [Fact]
    public void ACopyOfYourOwnThemeKeepsItsNonColorVariables()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge Dark.sublime-theme", Theme));
        t.Loose("User", "Mine.sublime-theme", """
            { "extends": "Merge Dark.sublime-theme", "variables": { "padding": 4, "font": { "face": "X" }, "header_bg": "#123456" }, "rules": [] }
            """);
        var doc = ThemeDocument.Load(t.Install, "Mine.sublime-theme");
        var copy = ThemeWriter.SaveAs(doc, "Mine Too");
        var json = SublimeJson.ParseObject(File.ReadAllText(t.User(copy)));
        Assert.Equal(4, json["variables"]!["padding"]!.GetValue<int>());
        Assert.Equal("X", json["variables"]!["font"]!["face"]!.GetValue<string>());
    }
}
