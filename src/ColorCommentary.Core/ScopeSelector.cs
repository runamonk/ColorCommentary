using System.Text.RegularExpressions;

namespace ColorCommentary.Core;

// Enough of Sublime's scope selectors to color a preview: alternatives (, or |), descendants
// (spaces) and exclusions (" - "). Dotted names match by prefix: "comment" matches "comment.line.cs".
public static partial class ScopeSelector
{
    // -1 when it doesn't match; otherwise higher is more specific.
    public static double Score(string selector, string scope)
    {
        var elements = scope.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var best = -1.0;
        foreach (var alternative in selector.Replace('|', ',').Replace("(", "").Replace(")", "").Split(','))
        {
            var parts = Exclusion().Split(alternative);
            var include = parts[0].Trim();
            if (include.Length == 0 || parts.Skip(1).Any(ex => Match(ex.Trim(), elements) >= 0)) continue;
            best = Math.Max(best, Match(include, elements));
        }
        return best;
    }

    // The deepest element matched counts most, then how many dotted parts matched it, then how many atoms there were.
    private static double Match(string selector, string[] elements)
    {
        var atoms = selector.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (atoms.Length == 0) return -1;
        var next = 0;
        int deepest = -1, dots = 0;
        foreach (var atom in atoms)
        {
            var found = -1;
            for (var i = next; i < elements.Length; i++)
                if (elements[i] == atom || elements[i].StartsWith(atom + ".", StringComparison.Ordinal))
                {
                    found = i;
                    break;
                }
            if (found < 0) return -1;
            deepest = found;
            dots = atom.Count(c => c == '.') + 1;
            next = found + 1;
        }
        return deepest * 1000 + dots * 10 + atoms.Length;
    }

    [GeneratedRegex(@"\s-\s*")]
    private static partial Regex Exclusion();
}
