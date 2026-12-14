using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ColorCommentary.Core;

public enum ThemeKind { UiTheme, ColorScheme }

public enum Section { Variables, Globals, Rules }

// One value that can be edited: a variable, a global, or a color in one of a scheme's rules.
public sealed class Entry
{
    public required Section Section { get; init; }
    // The variable or global's name, or for a rule the property, such as foreground.
    public required string Key { get; init; }
    // Which rule, counting from 0 in the merged list; -1 for variables and globals.
    public int Rule { get; init; } = -1;
    public required string Label { get; init; }
    public required string Original { get; init; }
    public string Expression { get; set; } = "";
    // From the theme this one extends, not its own files.
    public bool Inherited { get; init; }
    // Whether it was a color when loaded; font names and half-expressions aren't.
    public bool IsColor { get; set; }
    // Not in the theme yet: it stays out until given a value. Hint is a value to start from.
    public bool Placeholder { get; init; }
    public string Hint { get; init; } = "";
    public bool Changed => Placeholder ? !Unset : Expression != Original;
    // A placeholder still without a value, so not part of the theme.
    public bool Unset => Placeholder && Expression.Trim().Length == 0;
}

// A rule of a color scheme, with its colors worked out, for drawing a preview.
public sealed record SchemeRule(string Scope, Rgba? Foreground, Rgba? Background, string? FontStyle);

// A UI theme or color scheme as Sublime sees it: all the files of that name merged, in load order.
public sealed class ThemeDocument
{
    // Colors a color scheme hands to UI themes, and the hue each --ish one is closest to.
    private static readonly (string Name, double Hue)[] Hues =
    [
        ("--redish", 0), ("--orangish", 30), ("--yellowish", 55), ("--greenish", 120),
        ("--cyanish", 180), ("--bluish", 215), ("--purplish", 270), ("--pinkish", 330)
    ];

    private static readonly string[] RuleColors = ["foreground", "background", "selection_foreground"];

    public required SublimeInstall Install { get; init; }
    public required ThemeKind Kind { get; init; }
    public required string FileName { get; init; }
    public required IReadOnlyList<Resource> Sources { get; init; }
    // The theme this one extends, by file name.
    public string? Extends { get; init; }
    public required List<Entry> Entries { get; init; }
    // A scheme's merged rules, variables and globals as loaded, including values that aren't text.
    public JsonArray Rules { get; init; } = [];
    public JsonObject RawVariables { get; init; } = [];
    public JsonObject RawGlobals { get; init; } = [];
    // What the color scheme gives a UI theme: --background, --foreground, --accent and the --ish hues.
    public IReadOnlyDictionary<string, string> SchemeValues { get; set; } = new Dictionary<string, string>();

    // Which file, and where in its rules, each of Rules came from; and how many rules each file had.
    public IReadOnlyList<(int Source, int Index)> RuleSources { get; private init; } = [];
    public IReadOnlyList<int>? SourceRuleCounts { get; private init; }

    public string DisplayName => Path.GetFileNameWithoutExtension(FileName);
    // Saved by this app (or by hand) in User, so it can be changed in place.
    public bool IsYours => Sources.Count > 0 && Sources.All(s => s.Origin == Origin.User);
    public bool Changed => Entries.Any(e => e.Changed);

    public static ThemeKind KindOf(string fileName) =>
        fileName.EndsWith("-theme", StringComparison.OrdinalIgnoreCase) ? ThemeKind.UiTheme : ThemeKind.ColorScheme;

    // Throws IOException or JsonException when a file can't be read.
    public static ThemeDocument Load(SublimeInstall install, string fileName)
    {
        var sources = install.Named(fileName);
        if (sources.Count == 0) throw new FileNotFoundException($"{install.Name} has no {fileName}.");
        return KindOf(fileName) == ThemeKind.UiTheme ? LoadTheme(install, fileName, sources) : LoadScheme(install, fileName, sources);
    }

    private static ThemeDocument LoadTheme(SublimeInstall install, string fileName, IReadOnlyList<Resource> sources)
    {
        var files = sources.Select(s => (Source: s, Json: Parse(s))).ToList();
        var extends = files.Select(f => f.Json["extends"]?.GetValue<string>()).LastOrDefault(e => e != null);
        var inherited = extends == null ? [] : ThemeVariables(install, extends, [fileName]);
        var own = new List<(string Name, string Value)>();
        foreach (var (_, json) in files) Merge(own, Variables(json["variables"] as JsonObject));
        var entries = new List<Entry>();
        var ownNames = own.Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var (name, value) in inherited)
            if (!ownNames.Contains(name))
                AddEntry(entries, Section.Variables, name, name, value, inherited: true);
        foreach (var (name, value) in own) AddEntry(entries, Section.Variables, name, name, value, inherited: false);
        if (install.Product == SublimeProduct.Merge)
            foreach (var extra in Placeholders.MergeExtras.Where(x => entries.All(e => e.Key != x.Name)))
                entries.Add(new Entry { Section = Section.Variables, Key = extra.Name, Label = extra.Name, Original = "", Expression = "", Placeholder = true, Hint = extra.Hint });
        var document = new ThemeDocument { Install = install, Kind = ThemeKind.UiTheme, FileName = fileName, Sources = sources, Extends = extends, Entries = entries };
        document.MarkColors();
        return document;
    }

    // The variables a theme ends up with, through everything it extends.
    private static List<(string Name, string Value)> ThemeVariables(SublimeInstall install, string fileName, HashSet<string> seen)
    {
        if (!seen.Add(fileName)) return [];
        var files = install.Named(fileName).Select(s => Parse(s)).ToList();
        var extends = files.Select(f => f["extends"]?.GetValue<string>()).LastOrDefault(e => e != null);
        var result = extends == null ? [] : ThemeVariables(install, extends, seen);
        foreach (var json in files) Merge(result, Variables(json["variables"] as JsonObject));
        return result;
    }

    // Later values replace earlier ones of the same name, keeping the first one's place.
    private static void Merge(List<(string Name, string Value)> into, IEnumerable<(string Name, string Value)> from)
    {
        foreach (var (name, value) in from)
        {
            var at = into.FindIndex(v => v.Name == name);
            if (at >= 0) into[at] = (name, value);
            else into.Add((name, value));
        }
    }

    private static ThemeDocument LoadScheme(SublimeInstall install, string fileName, IReadOnlyList<Resource> sources)
    {
        var variables = new List<(string Name, string Value)>();
        var globals = new List<(string Name, string Value)>();
        var rules = new JsonArray();
        var ruleSources = new List<(int Source, int Index)>();
        var ruleCounts = new int[sources.Count];
        JsonObject rawVariables = [], rawGlobals = [];
        for (var s = 0; s < sources.Count; s++)
        {
            var source = sources[s];
            var json = Parse(source);
            Merge(variables, Variables(json["variables"] as JsonObject));
            Merge(globals, Variables(json["globals"] as JsonObject));
            foreach (var (raw, key) in new[] { (rawVariables, "variables"), (rawGlobals, "globals") })
                if (json[key] is JsonObject values)
                    foreach (var (name, value) in values) raw[name] = value?.DeepClone();
            if (json["rules"] is JsonArray more)
            {
                ruleCounts[s] = more.Count;
                for (var j = 0; j < more.Count; j++)
                    if (more[j] is JsonObject rule)
                    {
                        rules.Add(rule.DeepClone());
                        ruleSources.Add((s, j));
                    }
            }
        }
        var entries = new List<Entry>();
        foreach (var (name, value) in variables) AddEntry(entries, Section.Variables, name, name, value, false);
        foreach (var (name, value) in globals) AddEntry(entries, Section.Globals, name, name, value, false);
        foreach (var (name, hint) in Placeholders.Globals.Where(g => globals.All(x => x.Name != g.Name)))
            entries.Add(new Entry { Section = Section.Globals, Key = name, Label = name, Original = "", Expression = "", Placeholder = true, Hint = hint });
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = (JsonObject)rules[i]!;
            var label = rule["name"]?.GetValue<string>() is { Length: > 0 } named ? named : rule["scope"]?.ToString() ?? $"Rule {i + 1}";
            foreach (var property in RuleColors)
                if (Text(rule[property]) is { } value)
                    entries.Add(new Entry { Section = Section.Rules, Key = property, Rule = i, Label = label, Original = value, Expression = value });
        }
        var document = new ThemeDocument { Install = install, Kind = ThemeKind.ColorScheme, FileName = fileName, Sources = sources, Entries = entries, Rules = rules,
            RawVariables = rawVariables, RawGlobals = rawGlobals, RuleSources = ruleSources, SourceRuleCounts = ruleCounts };
        document.MarkColors();
        return document;
    }

    private static void AddEntry(List<Entry> entries, Section section, string key, string label, string value, bool inherited) =>
        entries.Add(new Entry { Section = section, Key = key, Label = label, Original = value, Expression = value, Inherited = inherited });

    private static JsonObject Parse(Resource source)
    {
        try { return SublimeJson.ParseObject(source.ReadText()); }
        catch (JsonException e) { throw new JsonException($"{source.FullPath} isn't valid: {e.Message}", e); }
    }

    // Only values that can be shown as text: strings, and [r, g, b(, a)] colors.
    private static IEnumerable<(string Name, string Value)> Variables(JsonObject? json)
    {
        if (json == null) yield break;
        foreach (var (name, node) in json)
            if (Text(node) is { } value) yield return (name, value);
    }

    private static string? Text(JsonNode? node)
    {
        if (node is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        if (node is JsonArray { Count: 3 or 4 } a && a.All(n => n is JsonValue x && x.TryGetValue<double>(out _)))
        {
            var n = a.Select(x => x!.GetValue<double>()).ToArray();
            string F(double d) => d.ToString(CultureInfo.InvariantCulture);
            return n.Length == 3 ? $"rgb({F(n[0])}, {F(n[1])}, {F(n[2])})"
                : $"rgba({F(n[0])}, {F(n[1])}, {F(n[2])}, {F(n[3] > 1 ? n[3] / 255 : n[3])})";
        }
        return null;
    }

    // Works out which entries are colors.
    public void MarkColors()
    {
        foreach (var entry in Entries) entry.IsColor = TryColor(entry.Placeholder ? entry.Hint : entry.Original, out _, out _);
    }

    // A variable's current expression, or what the color scheme supplies.
    public string? Lookup(string name)
    {
        for (var i = Entries.Count - 1; i >= 0; i--)
            if (Entries[i].Section == Section.Variables && Entries[i].Key == name && !Entries[i].Unset) return Entries[i].Expression;
        // Until a scheme is picked, the values a scheme supplies are a plain gray.
        if (name.StartsWith("--", StringComparison.Ordinal)) return SchemeValues.TryGetValue(name, out var given) ? given : "#808080";
        return null;
    }

    public bool TryColor(string expression, out Rgba color, out string? error) =>
        ColorExpression.TryEvaluate(expression, Lookup, out color, out error);

    public Rgba? Color(string? expression) =>
        expression != null && TryColor(expression, out var color, out _) ? color : null;

    // A global's color, such as background, or null.
    public Rgba? Global(string name) =>
        Color(Entries.LastOrDefault(e => e.Section == Section.Globals && e.Key == name && !e.Unset)?.Expression);

    // A theme variable's color, or null when it isn't set or isn't a color.
    public Rgba? Variable(string name) => Color(Lookup(name) == null ? null : $"var({name})");

    // The scheme's rules with the current edits, for the preview.
    public IReadOnlyList<SchemeRule> ResolvedRules()
    {
        var result = new List<SchemeRule>();
        for (var i = 0; i < Rules.Count; i++)
        {
            var rule = (JsonObject)Rules[i]!;
            string? Current(string key) => Entries.FirstOrDefault(e => e.Rule == i && e.Key == key)?.Expression;
            result.Add(new SchemeRule(rule["scope"]?.ToString() ?? "", Color(Current("foreground")), Color(Current("background")),
                rule["font_style"]?.ToString()));
        }
        return result;
    }

    // What this color scheme gives a UI theme to work with.
    public Dictionary<string, string> ThemeValues()
    {
        var background = Global("background") ?? new Rgba(255, 255, 255);
        var foreground = Global("foreground") ?? (background.Luminance > 0.4 ? new Rgba(0, 0, 0) : new Rgba(255, 255, 255));
        var values = new Dictionary<string, string>
        {
            ["--background"] = background.ToHex(),
            ["--foreground"] = foreground.ToHex(),
        };
        var candidates = ResolvedRules().Select(r => r.Foreground).OfType<Rgba>()
            .Concat(Entries.Where(e => e.Section == Section.Variables && e.IsColor).Select(e => Color(e.Expression)).OfType<Rgba>())
            .Where(c => c.A > 0.5)
            .Select(c => (Color: c, Hsl: c.ToHsl()))
            .Where(c => c.Hsl.S >= 0.25 && c.Hsl.L is >= 0.2 and <= 0.9)
            .ToList();
        var dark = background.Luminance < 0.4;
        foreach (var (name, hue) in Hues)
        {
            // A scheme may set them itself.
            if (Entries.Any(e => e.Section == Section.Variables && e.Key == name) && Variable(name) is { } own)
            {
                values[name] = own.ToHex();
                continue;
            }
            var best = candidates.Select(c => (c.Color, Distance: HueDistance(c.Hsl.H, hue))).Where(c => c.Distance <= 35)
                .OrderBy(c => c.Distance).Select(c => (Rgba?)c.Color).FirstOrDefault();
            values[name] = (best ?? Rgba.FromHsl(hue, 0.6, dark ? 0.65 : 0.45)).ToHex();
        }
        values["--accent"] = (Global("accent") ?? Color(values["--bluish"])!.Value).ToHex();
        return values;
    }

    private static double HueDistance(double a, double b)
    {
        var d = Math.Abs(a - b) % 360;
        return d > 180 ? 360 - d : d;
    }
}
