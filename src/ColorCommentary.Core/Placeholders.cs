using System.Text.Json.Nodes;

namespace ColorCommentary.Core;

// Things a theme or scheme can have but often doesn't. They're listed empty so they can be filled in.
public static class Placeholders
{
    // A Merge variable its own theme never uses, with the rules that make it do something.
    // Front rules go before the theme's own rules, the rest after: later rules win in Sublime.
    public sealed record Extra(string Name, string Hint, bool Front, params string[] Rules)
    {
        public IEnumerable<JsonObject> RuleObjects => Rules.Select(r => (JsonObject)JsonNode.Parse(r)!);
    }

    public static readonly Extra[] MergeExtras =
    [
        new("repository_tab_selected_bg", "var(header_bg)", false,
            """{ "class": "tab_control", "attributes": ["selected"], "layer1.tint": "var(repository_tab_selected_bg)" }"""),
        // The lines either side of the open repository tab; transparent takes them away.
        new("repository_tab_selected_edge", "var(blue)", false,
            """{ "class": "tab_control", "attributes": ["selected"], "layer3.tint": "var(repository_tab_selected_edge)", "layer3.opacity": 0.9 }"""),
        new("tab_label_selected", "var(label_color)", false,
            """{ "class": "tab_label", "parents": [{ "class": "tab_control", "attributes": ["selected"] }], "fg": "var(tab_label_selected)" }"""),
        // A general rule would also catch the selected tab, so the selected one gets Merge's own color back.
        new("tab_label_dim", "color(var(label_color) a(0.9))", true,
            """{ "class": "tab_label", "fg": "var(tab_label_dim)" }""",
            """{ "class": "tab_label", "parents": [{ "class": "tab_control", "attributes": ["selected"] }], "fg": "var(label_color)" }"""),
        new("details_tab_label_dim", "color(var(tab_button_fg) a(0.8))", true,
            """{ "class": "label_control", "parents": [{ "class": "details_tab_bar" }], "fg": "var(details_tab_label_dim)" }""",
            """{ "class": "label_control", "parents": [{ "class": "details_tab_bar" }, { "class": "tab", "attributes": ["selected"] }], "fg": "var(tab_button_fg)" }"""),
    ];

    // Color scheme globals Sublime knows, with an example value. Globals can't use each other through var(),
    // so the examples are plain colors.
    public static readonly (string Name, string Hint)[] Globals =
    [
        ("background", "#202020"), ("foreground", "#d0d0d0"), ("caret", "#d0d0d0"), ("invisibles", "#d0d0d04d"),
        ("line_highlight", "#ffffff10"), ("selection", "#ffffff33"), ("selection_foreground", "#ffffff"),
        ("selection_border", "#ffffff4d"), ("inactive_selection", "#ffffff1f"), ("inactive_selection_foreground", "#d0d0d0"),
        ("misspelling", "#e05050"), ("accent", "#4a90e2"), ("gutter", "#202020"),
        ("gutter_foreground", "#d0d0d066"), ("gutter_foreground_highlight", "#d0d0d0"),
        ("line_diff_added", "#50a050"), ("line_diff_modified", "#c0a040"), ("line_diff_deleted", "#c05050"),
        ("highlight", "#c0a040"), ("find_highlight", "#c0a040"), ("find_highlight_foreground", "#000000"),
        ("scroll_highlight", "#c0a040"), ("scroll_selected_highlight", "#ffffff66"),
        ("rulers", "#ffffff26"), ("guide", "#ffffff1a"), ("active_guide", "#ffffff4d"), ("stack_guide", "#ffffff33"),
        ("fold_marker", "#d0d0d0"), ("minimap_border", "#ffffff33"), ("shadow", "#0000004d"),
        ("brackets_foreground", "#d0d0d0"), ("brackets_options", "underline"),
        ("bracket_contents_foreground", "#d0d0d0"), ("bracket_contents_options", "underline"),
        ("tags_foreground", "#d0d0d0"), ("tags_options", "stippled_underline"),
        ("block_caret", "#d0d0d080"), ("selection_corner_style", "round"),
    ];

    // Adds the rules a Merge extra needs, unless the file has them already.
    internal static void AddRules(JsonObject theme, string name)
    {
        if (MergeExtras.FirstOrDefault(x => x.Name == name) is not { } extra) return;
        if (theme["rules"] is not JsonArray rules) theme["rules"] = rules = [];
        var at = 0;
        foreach (var rule in extra.RuleObjects)
        {
            if (rules.Any(r => JsonNode.DeepEquals(r, rule))) continue;
            if (extra.Front) rules.Insert(at++, rule);
            else rules.Add(rule);
        }
    }
}
