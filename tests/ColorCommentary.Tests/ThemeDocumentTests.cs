using ColorCommentary.Core;

namespace ColorCommentary.Tests;

public class ThemeDocumentTests
{
    private const string Base = """
        {
            // Comments and trailing commas, as Sublime allows.
            "variables": { "bg": "#101010", "fg": "white", "accent": "var(--accent)", "font_face": "system", "edge": [255, 0, 0], },
            "rules": [],
        }
        """;

    [Fact]
    public void AThemeShowsWhatItExtendsAsInherited()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge.sublime-theme", Base));
        t.Loose("Dracula", "Dracula.sublime-theme", """{ "extends": "Merge.sublime-theme", "variables": { "bg": "var(--background)", "pink": "#ff80bf" } }""");
        var doc = ThemeDocument.Load(t.Install, "Dracula.sublime-theme");
        Assert.Equal("Merge.sublime-theme", doc.Extends);
        Assert.Equal(["fg", "accent", "font_face", "edge", "bg", "pink"], doc.Entries.Where(e => !e.Placeholder).Select(e => e.Key));
        Assert.True(doc.Entries.Single(e => e.Key == "fg").Inherited);
        Assert.False(doc.Entries.Single(e => e.Key == "bg").Inherited);
        Assert.Equal("rgb(255, 0, 0)", doc.Entries.Single(e => e.Key == "edge").Expression);
        Assert.False(doc.Entries.Single(e => e.Key == "font_face").IsColor);
        Assert.False(doc.IsYours);
    }

    [Fact]
    public void AUserFileOfTheSameNameOverridesVariables()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge.sublime-theme", Base));
        t.Loose("User", "Merge.sublime-theme", """{ "variables": { "fg": "#eee" } }""");
        var doc = ThemeDocument.Load(t.Install, "Merge.sublime-theme");
        Assert.Equal("#eee", doc.Entries.Single(e => e.Key == "fg").Expression);
    }

    [Fact]
    public void ThemesGetTheirSchemeColorsFromTheSchemeAndEditsShowStraightAway()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge.sublime-theme", Base));
        t.Loose("Scheme", "Night.sublime-color-scheme", """
            {
                "variables": { "red": "#ff5555", "green": "#50fa7b" },
                "globals": { "background": "#282a36", "foreground": "#f8f8f2" },
                "rules": [ { "scope": "keyword", "foreground": "var(red)" }, { "scope": "string", "foreground": "var(green)" } ]
            }
            """);
        var scheme = ThemeDocument.Load(t.Install, "Night.sublime-color-scheme");
        var values = scheme.ThemeValues();
        Assert.Equal("#282A36", values["--background"]);
        Assert.Equal("#FF5555", values["--redish"]);
        Assert.Equal("#50FA7B", values["--greenish"]);
        // Nothing near purple, so a stand-in.
        Assert.NotEqual("#808080", values["--purplish"]);

        var theme = ThemeDocument.Load(t.Install, "Merge.sublime-theme");
        Assert.Equal("#808080", theme.Variable("accent")!.Value.ToHex());
        theme.SchemeValues = values;
        Assert.Equal(values["--accent"], theme.Variable("accent")!.Value.ToHex());
        theme.Entries.Single(e => e.Key == "bg").Expression = "color(var(fg) a(0.5))";
        Assert.Equal("#FFFFFF80", theme.Variable("bg")!.Value.ToHex());
        Assert.True(theme.Changed);
    }

    [Fact]
    public void ASchemesOwnHueVariablesWin()
    {
        using var t = new TestInstall();
        t.Loose("Scheme", "Own.sublime-color-scheme", """{ "variables": { "--redish": "#123456" }, "globals": { "background": "#000" }, "rules": [] }""");
        Assert.Equal("#123456", ThemeDocument.Load(t.Install, "Own.sublime-color-scheme").ThemeValues()["--redish"]);
    }

    [Fact]
    public void SchemesMergeGlobalsAndAddRules()
    {
        using var t = new TestInstall();
        t.BuiltIn("Color Scheme - Default", ("Mariana.sublime-color-scheme", """
            { "variables": { "blue": "#6699cc" }, "globals": { "background": "#303841", "caret": "var(blue)" },
              "rules": [ { "name": "Comment", "scope": "comment", "foreground": "#a6acb9", "font_style": "italic" } ] }
            """));
        t.Loose("User", "Mariana.sublime-color-scheme", """{ "globals": { "background": "#222" }, "rules": [ { "scope": "string", "foreground": "var(blue)" } ] }""");
        var doc = ThemeDocument.Load(t.Install, "Mariana.sublime-color-scheme");
        Assert.Equal("#222", doc.Entries.Single(e => e.Section == Section.Globals && e.Key == "background").Expression);
        Assert.Equal(2, doc.Rules.Count);
        Assert.Equal(["Comment", "string"], doc.Entries.Where(e => e.Section == Section.Rules).Select(e => e.Label));
        var rules = doc.ResolvedRules();
        Assert.Equal("#6699CC", rules[1].Foreground!.Value.ToHex());
        Assert.Equal("italic", rules[0].FontStyle);
    }

    [Theory]
    [InlineData("comment", "source.cs comment.line.cs", true)]
    [InlineData("comment.block", "source.cs comment.line.cs", false)]
    [InlineData("source comment", "source.cs comment.line.cs", true)]
    [InlineData("string - string.regexp", "source.cs string.regexp.cs", false)]
    [InlineData("keyword, string", "source.cs string.quoted.cs", true)]
    [InlineData("comm", "source.cs comment.line.cs", false)]
    public void ScopeSelectorsMatchByDottedPrefix(string selector, string scope, bool matches) =>
        Assert.Equal(matches, ScopeSelector.Score(selector, scope) >= 0);

    [Fact]
    public void TheDeeperAndLongerSelectorWins()
    {
        const string scope = "source.cs comment.line.double-slash.cs";
        Assert.True(ScopeSelector.Score("comment.line", scope) > ScopeSelector.Score("comment", scope));
        Assert.True(ScopeSelector.Score("comment", scope) > ScopeSelector.Score("source", scope));
    }

    [Fact]
    public void ARepeatedKeyKeepsItsLastValue()
    {
        using var t = new TestInstall();
        t.Loose("User", "Dup.sublime-color-scheme", """{ "variables": { "x": "red", "x": "blue" }, "rules": [] }""");
        var doc = ThemeDocument.Load(t.Install, "Dup.sublime-color-scheme");
        Assert.Equal("blue", doc.Entries.Single(e => e.Key == "x").Expression);
    }

    [Fact]
    public void PackagesLoadByNameWhetherBuiltInOrNot()
    {
        using var t = new TestInstall();
        t.BuiltIn("Z", ("Same.sublime-settings", "{}"));
        t.Loose("A", "Same.sublime-settings", "{}");
        Assert.Equal(["A", "Z"], t.Install.Named("Same.sublime-settings").Select(r => r.Package));
    }
}
