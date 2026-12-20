using System.Text.Json;
using System.Text.Json.Nodes;
using ColorCommentary.Core;

namespace ColorCommentary.Tests;

public class PaletteTests
{
    private const string Empty = """{ "variables": {}, "rules": [] }""";
    // The variables of Merge's own themes that the templates build on.
    private const string MergeParent = """
        { "variables": { "header_bg": "#303030", "tab_bar_bg": "var(header_bg)", "file_header_bg": "#404040",
          "side_bar_container_bg": "#353535", "label_color": "#dddddd" }, "rules": [] }
        """;

    private static TestInstall WithBuiltIns(SublimeProduct product)
    {
        var t = new TestInstall(product);
        if (product == SublimeProduct.Merge) t.BuiltIn("Theme - Merge", ("Merge Dark.sublime-theme", MergeParent), ("Merge.sublime-theme", MergeParent));
        else t.BuiltIn("Theme - Default", ("Default Dark.sublime-theme", Empty), ("Default.sublime-theme", Empty));
        return t;
    }

    private static JsonObject Colors(string base00 = "#101010")
    {
        var colors = new JsonObject();
        foreach (var key in Palette.Keys) colors[key] = key == "base00" ? base00 : "#808080";
        return colors;
    }

    private static JsonObject OneThemeRoot(string name, string base00 = "#101010") => new()
    {
        ["name"] = name,
        ["author"] = "me",
        ["variant"] = "dark",
        ["colors"] = Colors(base00),
        ["scheme"] = new JsonObject
        {
            ["variables"] = Colors(base00),
            ["globals"] = new JsonObject { ["background"] = "var(base00)" },
            ["rules"] = new JsonArray { new JsonObject { ["scope"] = "comment", ["foreground"] = "var(base04)" } }
        },
        ["text"] = new JsonObject { ["extends"] = "Default Dark.sublime-theme", ["variables"] = Colors(base00), ["rules"] = new JsonArray() },
        ["merge"] = new JsonObject
        {
            ["extends"] = "Merge Dark.sublime-theme",
            ["variables"] = WithMine(Colors(base00)),
            ["rules"] = new JsonArray()
        }
    };

    private static JsonObject WithMine(JsonObject colors)
    {
        colors["mine"] = "#111111";
        return colors;
    }

    private static string OneTheme(string name, string base00 = "#101010") => SublimeJson.Write(OneThemeRoot(name, base00));

    [Fact]
    public void TheShippedDefaultThemesAreAllComplete()
    {
        var themes = DefaultThemes.All;
        Assert.True(themes.Count >= 20);
        Assert.All(themes, t =>
        {
            Assert.Equal(16, t.Colors.Count);
            Assert.True(DefaultThemes.IsReservedName(t.Name));
            Assert.True(DefaultThemes.IsReservedName(t.Name.ToUpperInvariant()));
        });
        Assert.Contains(themes, t => !t.Dark);
        // Dracula is hand-made and lives in Merge's own Packages folder; a generated one would merge into it.
        Assert.DoesNotContain(themes, t => t.Name.Contains("Dracula", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(SublimeProduct.Merge)]
    [InlineData(SublimeProduct.Text)]
    public void EveryDefaultThemeMakesAThemeAndSchemeWhoseColorsAllWorkOut(SublimeProduct product)
    {
        using var t = WithBuiltIns(product);
        DefaultThemes.Materialize(t.Install, DefaultThemes.All);
        foreach (var palette in DefaultThemes.All)
        {
            var theme = ThemeDocument.Load(t.Install, palette.Name + ".sublime-theme");
            var scheme = ThemeDocument.Load(t.Install, palette.Name + ".sublime-color-scheme");
            Assert.True(DefaultThemes.IsDefault(theme) && DefaultThemes.IsDefault(scheme));
            Assert.False(theme.IsYours || scheme.IsYours);
            foreach (var entry in theme.Entries.Concat(scheme.Entries).Where(e => e.Expression.Length > 0))
                Assert.True(theme.TryColor(entry.Expression, out _, out var error) || scheme.TryColor(entry.Expression, out _, out error),
                    $"{palette.Name}: {entry.Key} = {entry.Expression}: {error}");
            Assert.Equal(palette.Colors["base00"], scheme.Global("background")!.Value.ToHex(), ignoreCase: true);
        }
    }

    // Every colored piece of every preview says where its color comes from, so clicking it finds that entry.
    // Thin lines are the exception: they sit in a wider tagged strip so they can be pointed at.
    [Theory]
    [InlineData(SublimeProduct.Merge)]
    [InlineData(SublimeProduct.Text)]
    public void EveryColoredPieceOfThePreviewCanBeClicked(SublimeProduct product)
    {
        using var t = WithBuiltIns(product);
        DefaultThemes.Materialize(t.Install, DefaultThemes.All);
        static bool Tagged(object? tag) => tag is string s && s.Split(' ')[0] is "var" or "global" or "rule";
        static bool Colored(Avalonia.Media.IBrush? brush) => brush is Avalonia.Media.ISolidColorBrush { Color.A: > 0 };
        foreach (var palette in DefaultThemes.All)
        {
            var theme = ThemeDocument.Load(t.Install, palette.Name + ".sublime-theme");
            var scheme = ThemeDocument.Load(t.Install, palette.Name + ".sublime-color-scheme");
            theme.SchemeValues = scheme.ThemeValues();
            foreach (var (what, preview) in new[] { ("theme", Preview.Build(theme, scheme, product)), ("scheme", Preview.Build(scheme, null, product)) })
                foreach (var piece in Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(preview).Prepend(preview).OfType<Avalonia.Controls.Control>())
                {
                    var where = $"{palette.Name} {product} {what}: {piece.GetType().Name} {(piece as Avalonia.Controls.TextBlock)?.Text}";
                    var background = piece switch { Avalonia.Controls.Border b => b.Background, Avalonia.Controls.Panel p => p.Background, _ => null };
                    if (Colored(background) && !Tagged(piece.Tag))
                        Assert.True(piece.Width <= 1 && Tagged((piece.Parent as Avalonia.Controls.Control)?.Tag), where);
                    if (piece is Avalonia.Controls.TextBlock text && text.IsSet(Avalonia.Controls.TextBlock.ForegroundProperty) && !Tagged(text.Tag))
                        Assert.True(text.Inlines?.Count > 0 && text.Inlines.All(i => Tagged(i.GetValue(Preview.RunSourceProperty))), where);
                }
        }
    }

    // Code stays readable on the background and on diff lines, with Merge's foreground_adjust applied there,
    // and deleted lines look red. Rosé Pine has no green, so its additions are its own blue-green.
    [Fact]
    public void EveryDefaultThemeReadsWell()
    {
        using var t = WithBuiltIns(SublimeProduct.Merge);
        DefaultThemes.Materialize(t.Install, DefaultThemes.All);
        var problems = new List<string>();
        foreach (var palette in DefaultThemes.All)
        {
            var scheme = ThemeDocument.Load(t.Install, palette.Name + ".sublime-color-scheme");
            var background = scheme.Global("background")!.Value;
            var rules = scheme.ResolvedRules();
            var lines = rules.Where(r => r.Scope is "diff.deleted" or "diff.deleted.char" or "diff.inserted" or "diff.inserted.char")
                .Select(r => (r.Scope, Background: r.Background!.Value.Over(background))).ToList();
            var deleted = lines.Single(l => l.Scope == "diff.deleted").Background.ToHsl().H;
            if (deleted is > 40 and < 320) problems.Add($"{palette.Name}: deleted lines aren't red ({deleted:0}°)");
            foreach (var rule in rules.Where(r => r.Foreground != null && r.Background == null))
            {
                var color = rule.Foreground!.Value.Over(background);
                var least = rule.Scope.StartsWith("comment") ? 3.7 : 3.9;
                if (Rgba.Contrast(color, background) < least) problems.Add($"{palette.Name}: {rule.Scope} on the background");
                var (h, s, l) = color.ToHsl();
                foreach (var (scope, under) in lines)
                {
                    var step = scope.EndsWith(".char") ? 0.12 : 0.08;
                    var adjusted = Rgba.FromHsl(h, s, l + (palette.Dark ? step : -step));
                    if (Rgba.Contrast(adjusted, under) < (scope.EndsWith(".char") ? 2.5 : 3))
                        problems.Add($"{palette.Name}: {rule.Scope} on {scope}");
                }
            }
        }
        Assert.Empty(problems);
    }

    [Fact]
    public void MergeGetsTheRightParentAndItsSchemeSettings()
    {
        using var t = WithBuiltIns(SublimeProduct.Merge);
        var light = DefaultThemes.All.First(p => !p.Dark);
        var made = DefaultThemes.Create(t.Install, light, "Bright");

        Assert.Equal("Merge.sublime-theme", ThemeDocument.Load(t.Install, made.Theme).Extends);
        foreach (var area in new[] { "Diff", "File Mode", "Commit Message", "Git Output", "Widget" })
            Assert.Equal("Bright.sublime-color-scheme", ThemeWriter.Setting(t.Install, $"{area} - Bright.sublime-settings", "color_scheme"));
        Assert.Equal("Bright.sublime-color-scheme", ThemeWriter.SchemeFor(t.Install, made.Theme));
    }

    [Fact]
    public void NothingThatExistsIsWrittenOver()
    {
        using var t = WithBuiltIns(SublimeProduct.Merge);
        var dracula = t.Loose("Dracula", "Dracula.sublime-theme", """{ "extends": "Merge.sublime-theme", "variables": { "mine": "#ff79c6" } }""");
        t.Loose("User", "Diff - Taken.sublime-settings", """{ "color_scheme": "Other.sublime-color-scheme" }""");
        var palette = DefaultThemes.All[0];

        Assert.NotNull(DefaultThemes.Problem(t.Install, "Dracula"));
        Assert.NotNull(DefaultThemes.Problem(t.Install, "Taken"));
        Assert.NotNull(DefaultThemes.Problem(t.Install, "nord"));
        Assert.Throws<IOException>(() => DefaultThemes.Create(t.Install, palette, "Dracula"));
        Assert.Throws<IOException>(() => DefaultThemes.Create(t.Install, palette, "nord"));
        Assert.False(File.Exists(t.User("Dracula.sublime-theme")));
        Assert.False(File.Exists(t.User("Taken.sublime-theme")));
        Assert.Contains("#ff79c6", File.ReadAllText(dracula));
    }

    [Fact]
    public void OneThisAppMadeCanBeRemadeAndTheOldFilesAreKept()
    {
        using var t = WithBuiltIns(SublimeProduct.Merge);
        var palettes = DefaultThemes.All;
        DefaultThemes.Create(t.Install, palettes[0], "Mine");
        var before = File.ReadAllText(t.User("Mine.sublime-color-scheme"));
        t.Install.Refresh();

        Assert.True(DefaultThemes.Replaceable(t.Install, "Mine"));
        Assert.Null(DefaultThemes.Problem(t.Install, "Mine"));
        DefaultThemes.Create(t.Install, palettes[1], "Mine");

        Assert.Equal(before, File.ReadAllText(t.User("Mine.sublime-color-scheme.bak")));
        Assert.Contains(palettes[1].Colors["base00"], File.ReadAllText(t.User("Mine.sublime-color-scheme")), StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(t.User("Mine.sublime-theme.bak")));
    }

    [Fact]
    public void HandMadeThemesAreNotReplaced()
    {
        using var t = WithBuiltIns(SublimeProduct.Merge);
        t.Loose("Dracula", "Dracula.sublime-theme", """{ "extends": "Merge.sublime-theme", "variables": { "mine": "#ff79c6" } }""");
        t.Loose("User", "Mine.sublime-theme", """{ "extends": "Merge.sublime-theme", "variables": { "mine": "#ff79c6" } }""");
        t.Loose("User", "Mine.sublime-color-scheme", """{ "variables": {}, "rules": [] }""");

        Assert.False(DefaultThemes.Replaceable(t.Install, "Dracula"));
        Assert.False(DefaultThemes.Replaceable(t.Install, "Mine"));
        Assert.NotNull(DefaultThemes.Problem(t.Install, "Mine"));
    }

    [Fact]
    public void UsingItInTextSwitchesThemeAndScheme()
    {
        using var t = WithBuiltIns(SublimeProduct.Text);
        var made = DefaultThemes.Create(t.Install, DefaultThemes.All[0], "Pair");
        DefaultThemes.Use(t.Install, made);

        Assert.Equal("Pair.sublime-theme", ThemeWriter.CurrentTheme(t.Install));
        Assert.Equal("Pair.sublime-color-scheme", ThemeWriter.SchemeFor(t.Install, made.Theme));
    }

    [Fact]
    public void ABrokenDefaultThemeIsTurnedAway()
    {
        Assert.Throws<InvalidDataException>(() => DefaultThemes.Parse("""{ "name": "Bad", "colors": {} }"""));
        Assert.Throws<InvalidDataException>(() => DefaultThemes.Parse("""{ "colors": {} }"""));
        var badColors = OneThemeRoot("Bad", "red");
        Assert.Throws<InvalidDataException>(() => DefaultThemes.Parse(SublimeJson.Write(badColors)));
        var badVariant = OneThemeRoot("Bad");
        badVariant["variant"] = "purple";
        Assert.Throws<InvalidDataException>(() => DefaultThemes.Parse(SublimeJson.Write(badVariant)));
        Assert.Throws<InvalidDataException>(() => DefaultThemes.Parse("{}"));
        Assert.ThrowsAny<JsonException>(() => DefaultThemes.Parse("{ nope"));
    }

    [Fact]
    public void SavingADefaultThemeWritesOnlyItsOwnJsonFile()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cc-defaults-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "One.json"), OneTheme("One"));
            File.WriteAllText(Path.Combine(folder, "Two.json"), OneTheme("Two", "#202020"));
            using var t = WithBuiltIns(SublimeProduct.Merge);
            DefaultThemes.Materialize(t.Install, DefaultThemes.ParseFolder(folder));

            var scheme = ThemeDocument.Load(t.Install, "One.sublime-color-scheme");
            scheme.Entries.Single(e => e.Section == Section.Variables && e.Key == "base00").Expression = "#123456";
            scheme.Entries.Single(e => e.Section == Section.Rules && e.Key == "foreground").Expression = "#abcdef";
            DefaultThemes.Save(scheme, folder);

            var one = SublimeJson.ParseObject(File.ReadAllText(Path.Combine(folder, "One.json")));
            Assert.Equal("#123456", one["colors"]!["base00"]!.GetValue<string>());
            foreach (var part in new[] { "scheme", "text", "merge" })
                Assert.Equal("#123456", one[part]!["variables"]!["base00"]!.GetValue<string>());
            Assert.Equal("#abcdef", one["scheme"]!["rules"]![0]!["foreground"]!.GetValue<string>());
            Assert.Equal("#202020", SublimeJson.ParseObject(File.ReadAllText(Path.Combine(folder, "Two.json")))["colors"]!["base00"]!.GetValue<string>());

            var ui = ThemeDocument.Load(t.Install, "One.sublime-theme");
            ui.Entries.Single(e => e.Key == "mine").Expression = "#ff00ff";
            DefaultThemes.Save(ui, folder);
            one = SublimeJson.ParseObject(File.ReadAllText(Path.Combine(folder, "One.json")));
            Assert.Equal("#ff00ff", one["merge"]!["variables"]!["mine"]!.GetValue<string>());
            Assert.Equal("#abcdef", one["scheme"]!["rules"]![0]!["foreground"]!.GetValue<string>());

            DefaultThemes.Materialize(t.Install, DefaultThemes.ParseFolder(folder));
            Assert.Equal("#ff00ff", ThemeDocument.Load(t.Install, "One.sublime-theme").Entries.Single(e => e.Key == "mine").Expression);

            t.Loose("User", "Mine.sublime-theme", """{ "extends": "Merge.sublime-theme", "variables": { "mine": "#ff79c6" } }""");
            Assert.Throws<InvalidOperationException>(() => DefaultThemes.Save(ThemeDocument.Load(t.Install, "Mine.sublime-theme"), folder));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void MaterializeDropsFilesForThemesThatAreNoLongerShipped()
    {
        using var t = WithBuiltIns(SublimeProduct.Merge);
        var first = DefaultThemes.All[0];
        var second = DefaultThemes.All[1];
        DefaultThemes.Materialize(t.Install, [first]);
        var package = Path.Combine(t.Install.PackagesFolder, DefaultThemes.PackageName);
        Assert.True(File.Exists(Path.Combine(package, first.Name + ".sublime-theme")));

        DefaultThemes.Materialize(t.Install, [second]);

        Assert.False(File.Exists(Path.Combine(package, first.Name + ".sublime-theme")));
        Assert.False(File.Exists(Path.Combine(package, first.Name + ".sublime-color-scheme")));
        Assert.False(File.Exists(Path.Combine(package, $"Diff - {first.Name}.sublime-settings")));
        Assert.True(File.Exists(Path.Combine(package, second.Name + ".sublime-theme")));
    }

    [Fact]
    public void SavingADefaultFindsItsFileByNameOrPutsItBack()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cc-defaults-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        try
        {
            using var t = WithBuiltIns(SublimeProduct.Merge);
            DefaultThemes.Materialize(t.Install, DefaultThemes.All);

            // Renamed: saved into the file that holds it, not a new one.
            File.WriteAllText(Path.Combine(folder, "Renamed.json"), OneTheme("Nord"));
            var scheme = ThemeDocument.Load(t.Install, "Nord.sublime-color-scheme");
            scheme.Entries.Single(e => e.Section == Section.Variables && e.Key == "base00").Expression = "#123456";
            Assert.Equal(Path.Combine(folder, "Renamed.json"), DefaultThemes.Save(scheme, folder));
            Assert.Single(Directory.GetFiles(folder));

            // Gone: put back from the copy built into the app, with the edit.
            File.Delete(Path.Combine(folder, "Renamed.json"));
            scheme = ThemeDocument.Load(t.Install, "Nord.sublime-color-scheme");
            scheme.Entries.Single(e => e.Section == Section.Variables && e.Key == "base00").Expression = "#654321";
            var path = DefaultThemes.Save(scheme, folder);
            Assert.Equal(Path.Combine(folder, "Nord.json"), path);
            var nord = DefaultThemes.Parse(File.ReadAllText(path));
            Assert.Equal("#654321", nord.Colors["base00"]);
            Assert.Equal(DefaultThemes.All.Single(d => d.Name == "Nord").Colors["base05"], nord.Colors["base05"]);
            Assert.True(JsonNode.DeepEquals(DefaultThemes.All.Single(d => d.Name == "Nord").Scheme["rules"], nord.Scheme["rules"]));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void UsingADefaultThemeInTextAlsoSwitchesItsScheme()
    {
        using var t = WithBuiltIns(SublimeProduct.Text);
        t.Loose("User", "Preferences.sublime-settings", """{ "color_scheme": "Mariana.sublime-color-scheme" }""");
        DefaultThemes.Materialize(t.Install, DefaultThemes.All);

        ThemeWriter.Use(ThemeDocument.Load(t.Install, "Nord.sublime-theme"));
        Assert.Equal("Nord.sublime-theme", ThemeWriter.CurrentTheme(t.Install));
        Assert.Equal("Nord.sublime-color-scheme", ThemeWriter.Setting(t.Install, "Preferences.sublime-settings", "color_scheme"));

        // Any other theme leaves the scheme alone.
        ThemeWriter.Use(ThemeDocument.Load(t.Install, "Default Dark.sublime-theme"));
        Assert.Equal("Nord.sublime-color-scheme", ThemeWriter.Setting(t.Install, "Preferences.sublime-settings", "color_scheme"));
    }

    [Fact]
    public void OldUserCopiesOfADefaultAreMovedToBackup()
    {
        using var t = WithBuiltIns(SublimeProduct.Merge);
        var nord = DefaultThemes.All.Single(d => d.Name == "Nord");
        foreach (var file in new[] { "Nord.sublime-theme", "nord.sublime-color-scheme", "Diff - Nord.sublime-settings",
                     "Commit Message (Read Only) - Nord.sublime-settings", "Nord.sublime-theme.bak", "Nord Custom.sublime-theme",
                     "Preferences.sublime-settings", "Something - Nord.sublime-settings" })
            t.Loose("User", file, "{}");
        var backup = Path.Combine(t.Root, "backup");

        Assert.Equal(5, DefaultThemes.MoveUserCopies(t.Install, [nord], backup));

        Assert.True(File.Exists(Path.Combine(backup, "Nord.sublime-theme")));
        Assert.True(File.Exists(Path.Combine(backup, "Nord.sublime-theme.bak")));
        Assert.False(File.Exists(t.User("Nord.sublime-theme")));
        Assert.False(File.Exists(t.User("nord.sublime-color-scheme")));
        Assert.True(File.Exists(t.User("Nord Custom.sublime-theme")));
        Assert.True(File.Exists(t.User("Preferences.sublime-settings")));
        Assert.True(File.Exists(t.User("Something - Nord.sublime-settings")));
        Assert.Equal(0, DefaultThemes.MoveUserCopies(t.Install, [nord], backup));

        DefaultThemes.Materialize(t.Install, [nord]);
        Assert.True(DefaultThemes.IsDefault(ThemeDocument.Load(t.Install, "Nord.sublime-theme")));
        Assert.Single(t.Install.Named("Nord.sublime-theme"));
    }

    [Fact]
    public void ADefaultThemeJSONFileNeedsAUniqueUsableName()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cc-defaults-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "A.json"), OneTheme("Same"));
            File.WriteAllText(Path.Combine(folder, "B.json"), OneTheme("same"));
            Assert.Throws<InvalidDataException>(() => DefaultThemes.ParseFolder(folder));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void DefaultsAreOnlyWritableWhenRunningFromTheRepository()
    {
        var root = Path.Combine(Path.GetTempPath(), "cc-repo-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var bin = Path.Combine(root, "src", "ColorCommentary", "bin", "Debug", "net10.0");
            var themes = Path.Combine(root, "themes");
            Directory.CreateDirectory(bin);
            Directory.CreateDirectory(themes);
            File.WriteAllText(Path.Combine(root, "ColorCommentary.slnx"), "<Solution />");
            Assert.Equal(themes, DefaultThemes.FindFolder(bin));
            Assert.Null(DefaultThemes.FindFolder(Path.Combine(root, "artifacts", "ColorCommentary")));
            Assert.Null(DefaultThemes.FindFolder(Path.Combine(Path.GetTempPath(), "cc-elsewhere")));
        }
        finally { Directory.Delete(root, true); }
    }
}
