using System.Text.Json.Nodes;
using ColorCommentary.Core;

namespace ColorCommentary.Tests;

public class PlaceholderTests
{
    private const string Merge = """{ "variables": { "header_bg": "#303030", "label_color": "#dddddd", "tab_button_fg": "#cccccc" }, "rules": [] }""";

    [Fact]
    public void AMergeVariableItsThemeLacksIsListedEmptyAndUnused()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge Dark.sublime-theme", Merge));
        t.Loose("User", "Mine.sublime-theme", """{ "extends": "Merge Dark.sublime-theme", "variables": { "header_bg": "#ff0000" } }""");
        var doc = ThemeDocument.Load(t.Install, "Mine.sublime-theme");

        var tab = doc.Entries.Single(e => e.Key == "repository_tab_selected_bg");
        Assert.True(tab.Placeholder);
        Assert.True(tab.Unset);
        Assert.False(tab.Changed);
        Assert.True(tab.IsColor);
        Assert.Null(doc.Variable("repository_tab_selected_bg"));
        Assert.False(doc.Changed);
    }

    [Fact]
    public void GivingOneAValueAndSavingAddsItAndTheRuleThatUsesIt()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge Dark.sublime-theme", Merge));
        var path = t.Loose("User", "Mine.sublime-theme", """
            { "extends": "Merge Dark.sublime-theme", "variables": { "header_bg": "#ff0000" },
              "rules": [ { "class": "tab_label", "parents": [{ "class": "tab_control", "attributes": ["selected"] }], "font.bold": true } ] }
            """);
        var doc = ThemeDocument.Load(t.Install, "Mine.sublime-theme");
        doc.Entries.Single(e => e.Key == "repository_tab_selected_bg").Expression = "#202020";
        doc.Entries.Single(e => e.Key == "tab_label_dim").Expression = "#808080";
        ThemeWriter.Save(doc);

        var json = SublimeJson.ParseObject(File.ReadAllText(path));
        Assert.Equal("#202020", json["variables"]!["repository_tab_selected_bg"]!.GetValue<string>());
        Assert.Equal("#808080", json["variables"]!["tab_label_dim"]!.GetValue<string>());
        // Untouched ones stay out.
        Assert.Null(json["variables"]!["tab_label_selected"]);
        var rules = json["rules"]!.AsArray().Select(r => r!.ToJsonString()).ToList();
        // The general label rule goes first so the theme's own rules still win; the selected tab's rule goes last.
        Assert.Contains("var(tab_label_dim)", rules[0]);
        Assert.Contains("\"font.bold\":true", rules[2]);
        Assert.Contains("var(repository_tab_selected_bg)", rules[^1]);

        var again = ThemeDocument.Load(t.Install, "Mine.sublime-theme");
        Assert.False(again.Entries.Single(e => e.Key == "repository_tab_selected_bg").Placeholder);
        // Saving again doesn't add the rules twice.
        again.Entries.Single(e => e.Key == "header_bg").Expression = "#00ff00";
        ThemeWriter.Save(again);
        Assert.Equal(rules.Count, SublimeJson.ParseObject(File.ReadAllText(path))["rules"]!.AsArray().Count);
    }

    [Fact]
    public void TheOpenTabsEdgesGetTheirOwnColor()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge Dark.sublime-theme", Merge));
        var path = t.Loose("User", "Mine.sublime-theme", """{ "extends": "Merge Dark.sublime-theme", "variables": { "header_bg": "#ff0000" } }""");
        var doc = ThemeDocument.Load(t.Install, "Mine.sublime-theme");
        Assert.True(doc.Entries.Single(e => e.Key == "repository_tab_selected_edge").Placeholder);
        doc.Entries.Single(e => e.Key == "repository_tab_selected_edge").Expression = "transparent";
        ThemeWriter.Save(doc);

        var json = SublimeJson.ParseObject(File.ReadAllText(path));
        Assert.Equal("transparent", json["variables"]!["repository_tab_selected_edge"]!.GetValue<string>());
        Assert.Contains(json["rules"]!.AsArray(), r => r!["layer3.tint"]?.GetValue<string>() == "var(repository_tab_selected_edge)");

        // The shipped themes draw theirs from it too, so it isn't tied to blue.
        var shipped = DefaultThemes.Load(null);
        Assert.NotEmpty(shipped);
        foreach (var theme in shipped)
        {
            Assert.Equal("var(blue)", theme.MergeTheme["variables"]!["repository_tab_selected_edge"]!.GetValue<string>());
            Assert.DoesNotContain(theme.MergeTheme["rules"]!.AsArray(), r => r!["layer3.tint"]?.GetValue<string>() == "var(blue)");
        }
    }

    [Fact]
    public void AMissingSchemeGlobalIsListedAndOnlySavedOnceFilledIn()
    {
        using var t = new TestInstall();
        var path = t.Loose("User", "Night.sublime-color-scheme", """{ "globals": { "background": "#101820", "foreground": "#e0e0e0" }, "rules": [] }""");
        var doc = ThemeDocument.Load(t.Install, "Night.sublime-color-scheme");
        Assert.True(doc.Entries.Single(e => e.Key == "gutter").Placeholder);
        Assert.Null(doc.Global("gutter"));

        var copy = ThemeWriter.SaveAs(doc, "Copy");
        Assert.Null(SublimeJson.ParseObject(File.ReadAllText(t.User(copy)))["globals"]!["gutter"]);

        doc.Entries.Single(e => e.Key == "gutter").Expression = "#000000";
        Assert.Equal("#000000", doc.Global("gutter")?.ToHex());
        ThemeWriter.Save(doc);
        Assert.Equal("#000000", SublimeJson.ParseObject(File.ReadAllText(path))["globals"]!["gutter"]!.GetValue<string>());
    }
}
