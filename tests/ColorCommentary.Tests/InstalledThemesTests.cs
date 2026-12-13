using ColorCommentary.Core;

namespace ColorCommentary.Tests;

// Reads the real Sublime Text and Merge on this computer, if there are any. Nothing is written.
public class InstalledThemesTests
{
    [Theory]
    [InlineData(SublimeProduct.Merge)]
    [InlineData(SublimeProduct.Text)]
    public void EveryColorInTheInstalledThemesWorksOut(SublimeProduct product)
    {
        var install = SublimeInstall.Find(product);
        if (install == null) Assert.Skip($"{product} isn't installed here.");
        var names = install.Resources.Select(r => r.Name)
            .Where(n => n.EndsWith(".sublime-theme") || n.EndsWith(".sublime-color-scheme") || n.EndsWith(".hidden-color-scheme"))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.NotEmpty(names);
        var problems = new List<string>();
        foreach (var name in names)
        {
            var doc = ThemeDocument.Load(install, name);
            foreach (var entry in doc.Entries)
            {
                // Only values written as a color; fonts, options and half-expressions aren't.
                var looksLikeColor = entry.Expression.StartsWith('#') || entry.Expression.StartsWith("rgb") ||
                    entry.Expression.StartsWith("hsl") || entry.Expression.StartsWith("color(");
                if (looksLikeColor && !doc.TryColor(entry.Expression, out _, out var error))
                    problems.Add($"{name} {entry.Key}: {entry.Expression} ({error})");
            }
        }
        Assert.Empty(problems);
    }
}
