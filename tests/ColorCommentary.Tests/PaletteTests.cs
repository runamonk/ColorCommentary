using System.Net;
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

    private static string One(string name, string base00 = "#101010") =>
        $$"""{ "palettes": [ { "name": "{{name}}", "author": "me", "variant": "dark", "colors": { {{string.Join(", ",
            Palette.Keys.Select(k => $"\"{k}\": \"{(k == "base00" ? base00 : "#808080")}\""))}} } } ] }""";

    [Fact]
    public void TheShippedPalettesAreAllComplete()
    {
        var palettes = Palette.Parse(PaletteStore.Shipped());
        Assert.True(palettes.Count >= 20);
        Assert.All(palettes, p => Assert.Equal(16, p.Colors.Count));
        Assert.Contains(palettes, p => !p.Dark);
        // Dracula is hand-made and lives in Merge's own Packages folder; a generated one would merge into it.
        Assert.DoesNotContain(palettes, p => p.Name.Contains("Dracula", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(SublimeProduct.Merge)]
    [InlineData(SublimeProduct.Text)]
    public void EveryPaletteMakesAThemeAndSchemeWhoseColorsAllWorkOut(SublimeProduct product)
    {
        using var t = WithBuiltIns(product);
        foreach (var palette in Palette.Parse(PaletteStore.Shipped()))
        {
            var made = PaletteThemes.Create(t.Install, palette, palette.Name);
            var theme = ThemeDocument.Load(t.Install, made.Theme);
            var scheme = ThemeDocument.Load(t.Install, made.Scheme);
            Assert.True(theme.IsYours && scheme.IsYours);
            foreach (var entry in theme.Entries.Concat(scheme.Entries).Where(e => e.Expression.Length > 0))
                Assert.True(theme.TryColor(entry.Expression, out _, out var error) || scheme.TryColor(entry.Expression, out _, out error),
                    $"{palette.Name}: {entry.Key} = {entry.Expression}: {error}");
            Assert.Equal(palette.Colors["base00"], scheme.Global("background")!.Value.ToHex(), ignoreCase: true);
        }
    }

    // Code stays readable on the background and on diff lines, with Merge's foreground_adjust applied there,
    // and deleted lines look red. Rosé Pine has no green, so its additions are its own blue-green.
    [Fact]
    public void EveryPaletteReadsWell()
    {
        using var t = WithBuiltIns(SublimeProduct.Merge);
        var problems = new List<string>();
        foreach (var palette in Palette.Parse(PaletteStore.Shipped()))
        {
            var scheme = ThemeDocument.Load(t.Install, PaletteThemes.Create(t.Install, palette, palette.Name).Scheme);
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
        var light = Palette.Parse(PaletteStore.Shipped()).First(p => !p.Dark);
        var made = PaletteThemes.Create(t.Install, light, "Bright");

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
        var palette = Palette.Parse(PaletteStore.Shipped())[0];

        Assert.NotNull(PaletteThemes.Problem(t.Install, "Dracula"));
        Assert.NotNull(PaletteThemes.Problem(t.Install, "Taken"));
        Assert.Throws<IOException>(() => PaletteThemes.Create(t.Install, palette, "Dracula"));
        Assert.False(File.Exists(t.User("Dracula.sublime-theme")));
        Assert.False(File.Exists(t.User("Taken.sublime-theme")));
        Assert.Contains("#ff79c6", File.ReadAllText(dracula));
    }

    [Fact]
    public void OneThisAppMadeCanBeRemadeAndTheOldFilesAreKept()
    {
        using var t = WithBuiltIns(SublimeProduct.Merge);
        var palettes = Palette.Parse(PaletteStore.Shipped());
        PaletteThemes.Create(t.Install, palettes[0], "Mine");
        var before = File.ReadAllText(t.User("Mine.sublime-color-scheme"));
        t.Install.Refresh();

        Assert.True(PaletteThemes.Replaceable(t.Install, "Mine"));
        Assert.Null(PaletteThemes.Problem(t.Install, "Mine"));
        PaletteThemes.Create(t.Install, palettes[1], "Mine");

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

        Assert.False(PaletteThemes.Replaceable(t.Install, "Dracula"));
        Assert.False(PaletteThemes.Replaceable(t.Install, "Mine"));
        Assert.NotNull(PaletteThemes.Problem(t.Install, "Mine"));
    }

    [Fact]
    public void UsingItInTextSwitchesThemeAndScheme()
    {
        using var t = WithBuiltIns(SublimeProduct.Text);
        var made = PaletteThemes.Create(t.Install, Palette.Parse(PaletteStore.Shipped())[0], "Pair");
        PaletteThemes.Use(t.Install, made);

        Assert.Equal("Pair.sublime-theme", ThemeWriter.CurrentTheme(t.Install));
        Assert.Equal("Pair.sublime-color-scheme", ThemeWriter.SchemeFor(t.Install, made.Theme));
    }

    [Fact]
    public void ABrokenPaletteIsTurnedAway()
    {
        Assert.Throws<InvalidDataException>(() => Palette.Parse(One("Bad", base00: "red")));
        Assert.Throws<InvalidDataException>(() => Palette.Parse("""{ "palettes": [ { "name": "", "colors": {} } ] }"""));
        Assert.Throws<InvalidDataException>(() => Palette.Parse("{}"));
    }

    [Fact]
    public async Task ThePulledCopyIsAddedAndOnlyFetchedWhenItChanged()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cc-palettes-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var store = new PaletteStore(folder);
            var answers = new Queue<HttpResponseMessage>();
            var asked = new List<HttpRequestMessage>();
            using var http = new HttpClient(new Fake(asked, answers));

            var fresh = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(One("Brand New")) };
            fresh.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"v1\"");
            answers.Enqueue(fresh);
            Assert.True(await store.Refresh(http, CancellationToken.None));
            Assert.Contains(store.Load(), p => p.Name == "Brand New");
            Assert.Contains(store.Load(), p => p.Name == "Nord");
            Assert.True(store.Fresh);

            answers.Enqueue(new HttpResponseMessage(HttpStatusCode.NotModified));
            Assert.False(await store.Refresh(http, CancellationToken.None));
            Assert.Equal("\"v1\"", asked[^1].Headers.IfNoneMatch.Single().ToString());

            // A broken download doesn't replace a good one.
            answers.Enqueue(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{ nope") });
            await Assert.ThrowsAnyAsync<Exception>(() => store.Refresh(http, CancellationToken.None));
            Assert.Contains(store.Load(), p => p.Name == "Brand New");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task AMissingFileIsNotAskedForAgainToday()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cc-palettes-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var store = new PaletteStore(folder);
            using var http = new HttpClient(new Fake([], new Queue<HttpResponseMessage>([new HttpResponseMessage(HttpStatusCode.NotFound)])));
            await Assert.ThrowsAsync<HttpRequestException>(() => store.Refresh(http, CancellationToken.None));
            Assert.True(store.Fresh);
            Assert.NotEmpty(store.Load());
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    private sealed class Fake(List<HttpRequestMessage> asked, Queue<HttpResponseMessage> answers) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            asked.Add(request);
            return Task.FromResult(answers.Dequeue());
        }
    }
}
