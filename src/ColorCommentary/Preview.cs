using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using ColorCommentary.Core;

namespace ColorCommentary;

// Rough mock-ups of the programs, drawn with the theme's own colors, so a change shows up somewhere you'd recognise.
internal static partial class Preview
{
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");

    private const string Sample = """
        // Greets everyone on the list
        using System;

        public class Greeter
        {
            private const int Times = 3;

            public void Run(string name)
            {
                for (var i = 0; i < Times; i++)
                    Console.WriteLine("Hello, " + name + "!");
                return;
            }
        }
        """;

    public static Control Build(ThemeDocument doc, ThemeDocument? scheme, SublimeProduct product)
    {
        if (doc.Kind == ThemeKind.ColorScheme) return SchemePreview(doc, product);
        return product == SublimeProduct.Merge ? MergePreview(doc, scheme) : TextPreview(doc, scheme);
    }

    private static IBrush Brush(Rgba c) => new SolidColorBrush(MainWindow.ToColor(c));

    private static Rgba Hex(string hex) => ColorExpression.Evaluate(hex, _ => null);

    // A theme variable, or a stand-in when the theme doesn't set it (or it isn't a color).
    private static Rgba V(ThemeDocument theme, string name, Rgba fallback) => theme.Variable(name) ?? fallback;

    // Marks a piece of the preview with where its color comes from, so clicking it can find that entry:
    // "var name fallback...", "global name" or "rule index [background]".
    public static T From<T>(this T element, string source) where T : Control
    {
        element.Tag = source;
        return element;
    }

    // The same for a run of code, which has no Tag.
    public static readonly AttachedProperty<string?> RunSourceProperty = AvaloniaProperty.RegisterAttached<Inline, string?>("RunSource", typeof(Preview));

    private static TextBlock Label(string text, Rgba color, double size = 12, FontWeight weight = FontWeight.Normal, string? from = null) =>
        new() { Text = text, Foreground = Brush(color), FontSize = size, FontWeight = weight, VerticalAlignment = VerticalAlignment.Center, Tag = from };

    private static Border Badge(string text, Rgba background, Rgba foreground, string? backFrom = null, string? textFrom = null) => new()
    {
        Background = Brush(background), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1), Margin = new Thickness(6, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center, Child = Label(text, foreground, 11, from: textFrom), Tag = backFrom
    };

    private static Border Box(Rgba background, Control child, Thickness? padding = null, string? from = null) =>
        new() { Background = Brush(background), Padding = padding ?? new Thickness(0), Child = child, Tag = from };

    // ---- Color schemes ----

    private static Control SchemePreview(ThemeDocument scheme, SublimeProduct product)
    {
        var colors = new Highlighter(scheme);
        var panel = new StackPanel { Spacing = 0 };
        panel.Children.Add(Editor(colors, highlightLine: 8, selectWord: ("name", 10)));
        panel.Children.Add(Box(colors.Background, Label(product == SublimeProduct.Merge ? "  A diff, as Sublime Merge shows it" : "  A diff",
            colors.Foreground.With(a: 0.55), 11, from: "global foreground"), new Thickness(0, 10, 0, 4), "global background"));
        panel.Children.Add(Diff(colors));
        return new Border { Background = Brush(colors.Background), Child = new ScrollViewer { Content = panel }, Tag = "global background" };
    }

    // ---- Sublime Merge ----

    private static Control MergePreview(ThemeDocument t, ThemeDocument? scheme)
    {
        var colors = scheme == null ? null : new Highlighter(scheme);
        var background = colors?.Background ?? Hex("#303841");
        var dark = background.Luminance < 0.4;
        var text = V(t, "text-heading", V(t, "label_color", dark ? Hex("#dddddd") : Hex("#333333")));
        var dim = V(t, "text", text.With(a: 0.7));
        var label = V(t, "label_color", text);
        var icon = V(t, "icon_button_fg", text);
        var headerBg = V(t, "header_bg", background);

        // One tab per repository along the top, the open one in the toolbar's color.
        var repoBar = V(t, "repository_tab_bar_bg", headerBg);
        var tabEdge = V(t, "repository_tab_bar_border_bg", label).With(a: 0.25);
        // Lines either side of the open tab, drawn at 0.9 opacity like the rule that sets them. Transparent hides them.
        var accent = t.Variable("repository_tab_selected_edge") is { } edge ? edge.With(a: edge.A * 0.9) : (Rgba?)null;
        var repoTabs = new StackPanel { Orientation = Orientation.Horizontal, Height = 32 };
        foreach (var (name, open) in new[] { ("div", false), ("Squeaker", false), ("color-commentary", true), ("SplitPersonality", false) })
        {
            var tab = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            tab.Children.Add(new Border { Width = 14, Height = 11, CornerRadius = new CornerRadius(2), Background = Brush(icon.With(a: 0.3)), VerticalAlignment = VerticalAlignment.Center, Tag = "var icon_button_fg" });
            tab.Children.Add(open
                ? Label(name, V(t, "tab_label_selected", label), weight: t.Variable("tab_label_selected") != null ? FontWeight.Bold : FontWeight.Normal, from: "var tab_label_selected label_color")
                : Label(name, V(t, "tab_label_dim", label.With(a: 0.9)), from: "var tab_label_dim label_color"));
            tab.Children.Add(Label("×", icon.With(a: 0.5), 13, from: "var icon_button_fg"));
            var face = new Border
            {
                Padding = new Thickness(12, 0), Child = tab, Background = Brush(open ? V(t, "repository_tab_selected_bg", headerBg) : repoBar),
                Tag = open ? "var repository_tab_selected_bg header_bg" : "var repository_tab_bar_bg"
            };
            // The lines at a tab's sides are their own pieces, a little wider than the line, so they can be pointed at and clicked.
            Border Line(HorizontalAlignment side, Rgba? color, string from) => new()
            {
                Width = 5, HorizontalAlignment = side, Background = Brushes.Transparent, Tag = from,
                Child = new Border { Width = 1, HorizontalAlignment = side, Background = color is { } c ? Brush(c) : null }
            };
            var cell = new Grid { Children = { face } };
            if (open)
            {
                // There even when the theme doesn't set them, so hovering says how to add them.
                cell.Children.Add(Line(HorizontalAlignment.Left, accent, "var repository_tab_selected_edge"));
                cell.Children.Add(Line(HorizontalAlignment.Right, accent ?? tabEdge, "var repository_tab_selected_edge"));
            }
            else cell.Children.Add(Line(HorizontalAlignment.Right, tabEdge, "var repository_tab_bar_border_bg"));
            repoTabs.Children.Add(cell);
        }
        repoTabs.Children.Add(new Border { Padding = new Thickness(10, 0), Child = Label("▾   +", icon.With(a: 0.6), 12, from: "var icon_button_fg") });

        // The toolbar.
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = 38 };
        Border HeaderButton(string glyph) => new()
        {
            Width = 28, Height = 24, CornerRadius = new CornerRadius(3), Background = Brush(V(t, "header_button_bg", background)), Tag = "var header_button_bg",
            Child = new TextBlock { Text = glyph, Foreground = Brush(icon), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                .From("var icon_button_fg text-heading label_color")
        };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 0) };
        foreach (var glyph in new[] { "◧", "◀", "▶" }) left.Children.Add(HeaderButton(glyph));
        header.Children.Add(left);
        var branch = new Border
        {
            Width = 220, Height = 24, CornerRadius = new CornerRadius(3), Background = Brush(V(t, "header_button_bg", background)), Tag = "var header_button_bg",
            HorizontalAlignment = HorizontalAlignment.Center, Child = new TextBlock
            {
                Text = "main", FontSize = 12, Foreground = Brush(V(t, "header_fg", text)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }.From("var header_fg text-heading label_color")
        };
        Grid.SetColumn(branch, 1);
        header.Children.Add(branch);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 0) };
        foreach (var glyph in new[] { "↓", "↑" }) right.Children.Add(HeaderButton(glyph));
        Grid.SetColumn(right, 2);
        header.Children.Add(right);

        // Locations, then the Commits / Files / Summary tabs.
        var tabBarBg = V(t, "tab_bar_bg", headerBg);
        var tabText = V(t, "tab_button_fg", label);
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*"), Height = 30 };
        columns.Children.Add(new Border
        {
            Background = Brush(tabBarBg), Tag = "var tab_bar_bg",
            Child = new TextBlock { Text = "Locations", FontSize = 12, Foreground = Brush(V(t, "toggle_button_fg_selected", label)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                .From("var toggle_button_fg_selected label_color")
        });
        var details = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (name, selected) in new[] { ("Commits", false), ("Files", false), ("Summary", true) })
            details.Children.Add(new Border
            {
                Width = 96, Background = selected ? Brush(V(t, "location_tab_bg", V(t, "detail_panel_bg", background))) : null, Tag = selected ? "var location_tab_bg detail_panel_bg" : null,
                Child = new TextBlock
                {
                    Text = name, FontSize = 12, FontWeight = selected ? FontWeight.Bold : FontWeight.Normal, Foreground = Brush(selected ? tabText : tabText.With(a: tabText.A * 0.8)),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }.From("var tab_button_fg label_color")
            });
        var detailsBar = Box(tabBarBg, details, from: "var tab_bar_bg");
        Grid.SetColumn(detailsBar, 1);
        columns.Children.Add(detailsBar);

        // Locations on the left.
        var sideRows = new StackPanel { Margin = new Thickness(0, 6) };
        void Heading(string name) => sideRows.Children.Add(new Border { Padding = new Thickness(10, 6, 10, 2), Child = Label("▸ " + name, V(t, "location_bar_heading_fg", dim), 11, FontWeight.Bold, "var location_bar_heading_fg text") });
        Heading("BRANCHES (2)");
        foreach (var (name, selected, hover) in new[] { ("main", true, false), ("feature/preview", false, true) })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Label(name, V(t, "location_bar_fg", text), weight: selected ? FontWeight.Bold : FontWeight.Normal, from: "var location_bar_fg text-heading label_color"));
            if (selected) row.Children.Add(Badge("2", V(t, "location_bar_ann_bg", dim.With(a: 0.25)), V(t, "location_bar_ann_fg", text), "var location_bar_ann_bg", "var location_bar_ann_fg"));
            sideRows.Children.Add(new Border
            {
                Padding = new Thickness(22, 3, 10, 3), Background = hover ? Brush(V(t, "location_bar_row_bg-hover", text.With(a: 0.1))) : null, Child = row,
                Tag = hover ? "var location_bar_row_bg-hover" : null
            });
        }
        Heading("REMOTES (1)");
        Heading("TAGS (5)");
        Heading("STASHES (0)");
        var side = Box(V(t, "side_bar_container_bg", background), sideRows, from: "var side_bar_container_bg");

        // Commits, each with its graph dot, message, author and time, and its tags and branches.
        var commits = new StackPanel();
        var edges = Enumerable.Range(0, 4).Select(i => V(t, $"commit_edge_{i}", Rgba.FromHsl(190 + i * 60, 0.6, 0.6))).ToArray();
        var primary = V(t, "commit_summary_fg-primary", text);
        var secondary = V(t, "commit_summary_fg-secondary", dim);
        var list = new (string Summary, string When, string? Tag, bool Branch)[]
        {
            ("Explain every variable", "now", "v1.0.4", true),
            ("Stop tabs keeping their selected look", "2 hours ago", "v1.0.3", false),
            ("Let New… replace a theme it made before", "yesterday", null, false),
        };
        for (var i = 0; i < list.Length; i++)
        {
            var (summary, when, tag, isBranch) = list[i];
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(6, 5) };
            var dot = new Border { Width = 8, Height = 8, Background = Brush(edges[0]), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Tag = "var commit_edge_0" };
            Grid.SetRowSpan(dot, 2);
            row.Children.Add(dot);
            var message = Label(summary, primary, weight: i == 0 ? FontWeight.Bold : FontWeight.Normal, from: "var commit_summary_fg-primary text-heading label_color");
            Grid.SetColumn(message, 1);
            row.Children.Add(message);
            var author = new TextBlock { Text = "Ron Hines", FontSize = 12, FontStyle = FontStyle.Italic, Foreground = Brush(secondary), Tag = "var commit_summary_fg-secondary text" };
            Grid.SetColumn(author, 1);
            Grid.SetRow(author, 1);
            row.Children.Add(author);
            var marks = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            if (tag != null) marks.Children.Add(Badge(tag, V(t, "tag_ann_bg", edges[1].With(a: 0.4)), V(t, "tag_ann_fg", text), "var tag_ann_bg", "var tag_ann_fg"));
            if (isBranch)
                marks.Children.Add(Badge("main", V(t, "commit_annotation_bg_inverted_0", edges[0]), V(t, "commit_annotation_fg_inverted", background),
                    "var commit_annotation_bg_inverted_0", "var commit_annotation_fg_inverted"));
            if (marks.Children.Count == 0) marks.Children.Add(new TextBlock { Text = when, FontSize = 12, FontStyle = FontStyle.Italic, Foreground = Brush(secondary), Tag = "var commit_summary_fg-secondary text" });
            Grid.SetColumn(marks, 2);
            Grid.SetRow(marks, 1);
            row.Children.Add(marks);
            commits.Children.Add(new Border { Background = i == 0 ? Brush(V(t, "commit_row_bg-hover", text.With(a: 0.08))) : null, Child = row, Tag = i == 0 ? "var commit_row_bg-hover" : null });
        }
        var commitList = Box(V(t, "commit_list_bg", background), commits, new Thickness(0, 2), "var commit_list_bg");

        // The commit's details and its diff.
        var detail = new StackPanel();
        var fields = new StackPanel { Margin = new Thickness(14, 10), Spacing = 4 };
        foreach (var (name, value) in new[] { ("Author", "Ron <ron@example.com>"), ("Date", "Sunday 13 December 2026"), ("Commit", "4f2a9c1") })
        {
            var field = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            field.Children.Add(new TextBlock { Text = name, Width = 60, FontSize = 12, FontStyle = FontStyle.Italic, Foreground = Brush(V(t, "field_name_fg", dim)), Tag = "var field_name_fg text" });
            field.Children.Add(Label(value, label, from: "var label_color text-heading"));
            fields.Children.Add(field);
        }
        detail.Children.Add(fields);
        var fileHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = 34 };
        fileHeader.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0),
            Children = { Label("src/Greeter.cs", label, 12, FontWeight.SemiBold, "var label_color text-heading"),
                Badge("+2 −1", V(t, "file_ann_bg", dim.With(a: 0.2)), V(t, "file_ann_fg", text), "var file_ann_bg", "var file_ann_fg") }
        });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 10, 0) };
        actions.Children.Add(Button("Discard", V(t, "button_bg", dim.With(a: 0.3)), V(t, "button_fg", text), "var button_fg").From("var button_bg"));
        actions.Children.Add(Button("Stage", V(t, "highlighted_button_light_bg", V(t, "button_bg", dim.With(a: 0.3))), V(t, "highlighted_button_light_fg", text),
            "var highlighted_button_light_fg").From("var highlighted_button_light_bg button_bg"));
        Grid.SetColumn(actions, 1);
        fileHeader.Children.Add(actions);
        detail.Children.Add(Box(V(t, "file_header_bg", text.With(a: 0.08).Over(background)), fileHeader, from: "var file_header_bg"));
        detail.Children.Add(Box(V(t, "hunk_header_bg", text.With(a: 0.12).Over(background)),
            Label("@@ -8,6 +8,7 @@ public class Greeter", label, 11, from: "var label_color text"), new Thickness(12, 5), "var hunk_header_bg"));
        if (colors != null) detail.Children.Add(Diff(colors));
        var detailPanel = Box(V(t, "detail_panel_bg", background), detail, from: "var detail_panel_bg");

        var middle = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        middle.Children.Add(commitList);
        Grid.SetRow(detailPanel, 1);
        middle.Children.Add(detailPanel);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*") };
        body.Children.Add(side);
        Grid.SetColumn(middle, 1);
        body.Children.Add(middle);

        var window = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*") };
        window.Children.Add(Box(repoBar, repoTabs, from: "var repository_tab_bar_bg"));
        var toolbar = Box(headerBg, header, from: "var header_bg");
        Grid.SetRow(toolbar, 1);
        window.Children.Add(toolbar);
        Grid.SetRow(columns, 2);
        window.Children.Add(columns);
        Grid.SetRow(body, 3);
        window.Children.Add(body);
        return new Border { Background = Brush(background), Child = window, Tag = "global background" };
    }

    private static Border Button(string text, Rgba background, Rgba foreground, string? textFrom = null) => new()
    {
        Background = Brush(background), CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 3), VerticalAlignment = VerticalAlignment.Center,
        Child = Label(text, foreground, 11, from: textFrom)
    };

    // ---- Sublime Text ----

    private static Control TextPreview(ThemeDocument t, ThemeDocument? scheme)
    {
        var colors = scheme == null ? null : new Highlighter(scheme);
        var background = colors?.Background ?? Hex("#303841");
        // Sublime Text picks the tab colors by how dark the color scheme is.
        var lum = background.Luminance;
        var shade = lum < 0.05 ? "dark" : lum < 0.15 ? "medium_dark" : lum < 0.4 ? "medium" : "light";
        var light = shade is "medium" or "light";
        var ui = V(t, "ui_bg", V(t, "dark_bg", background));
        var text = V(t, "text_fg", V(t, "foreground", colors?.Foreground ?? Hex("#d8dee9")));

        var sideRows = new StackPanel { Margin = new Thickness(0, 10) };
        sideRows.Children.Add(new Border { Padding = new Thickness(14, 4, 14, 8), Child = Label("FOLDERS", V(t, "sidebar_heading", text.With(a: 0.7)), 11, FontWeight.SemiBold, "var sidebar_heading text_fg") });
        foreach (var (name, depth, selected) in new[] { ("▾ color-commentary", 0, false), ("▸ src", 1, false), ("Greeter.cs", 2, true), ("Preview.cs", 2, false), ("README.md", 1, false) })
            sideRows.Children.Add(new Border
            {
                Padding = new Thickness(14 + depth * 14, 4, 14, 4),
                Background = selected ? Brush(V(t, "sidebar_row_selected", text.With(a: 0.15))) : null, Tag = selected ? "var sidebar_row_selected" : null,
                Child = Label(name, selected ? V(t, "sidebar_label_selected", V(t, "sidebar_label", text)) : V(t, "sidebar_label", text),
                    from: selected ? "var sidebar_label_selected sidebar_label text_fg" : "var sidebar_label text_fg")
            });
        var side = Box(V(t, "sidebar_bg", ui), sideRows, from: "var sidebar_bg ui_bg");
        side.Width = 190;

        var tabset = V(t, $"tabset_{shade}_bg", ui);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Height = 34 };
        var selectedLabel = V(t, light ? "file_tab_selected_light_label_color" : "file_tab_selected_label_color", colors?.Foreground ?? text);
        var otherLabel = V(t, light ? "file_tab_unselected_light_label_color" : "file_tab_unselected_label_color", selectedLabel.With(a: 0.6));
        tabs.Children.Add(new Border
        {
            Background = Brush(background), Padding = new Thickness(16, 0), CornerRadius = new CornerRadius(6, 6, 0, 0), Margin = new Thickness(6, 4, 0, 0),
            Child = Label("Greeter.cs", selectedLabel, from: light ? "var file_tab_selected_light_label_color" : "var file_tab_selected_label_color")
        }.From("global background"));
        tabs.Children.Add(new Border
        {
            Padding = new Thickness(16, 0), Margin = new Thickness(0, 4, 0, 0),
            Child = Label("Preview.cs", otherLabel, from: light ? "var file_tab_unselected_light_label_color" : "var file_tab_unselected_label_color")
        });

        var editor = colors == null ? (Control)new Border { Background = Brush(background) } : Editor(colors, highlightLine: 8, selectWord: ("name", 10));
        var status = Box(V(t, "status_bar_bg", ui), new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 20, Margin = new Thickness(12, 0), Height = 26,
            Children =
            {
                Label("Line 9, Column 14", V(t, "status_bar_label_color", text), 11, from: "var status_bar_label_color text_fg"),
                Label("Spaces: 4", V(t, "status_bar_label_color", text), 11, from: "var status_bar_label_color text_fg"),
                Label("C#", V(t, "status_bar_label_color", text), 11, from: "var status_bar_label_color text_fg")
            }
        }, from: "var status_bar_bg ui_bg");

        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        right.Children.Add(Box(tabset, tabs, from: $"var tabset_{shade}_bg ui_bg"));
        Grid.SetRow(editor, 1);
        right.Children.Add(editor);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        body.Children.Add(side);
        Grid.SetColumn(right, 1);
        body.Children.Add(right);

        var window = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        window.Children.Add(body);
        Grid.SetRow(status, 1);
        window.Children.Add(status);
        return new Border { Background = Brush(ui), Child = window, Tag = "var ui_bg" };
    }

    // ---- Code ----

    // Line numbers, the current line, a selected word and the caret, then highlighted code.
    private static Control Editor(Highlighter colors, int highlightLine, (string Word, int Line) selectWord)
    {
        var lines = Sample.Split('\n');
        var gutter = colors.Global("gutter_foreground") ?? colors.Foreground.With(a: 0.4);
        var stack = new StackPanel { Margin = new Thickness(0, 10) };
        for (var i = 0; i < lines.Length; i++)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*") };
            if (i == highlightLine && colors.Global("line_highlight") is { } current)
            {
                row.Background = Brush(current);
                row.Tag = "global line_highlight";
            }
            row.Children.Add(new TextBlock
            {
                Text = (i + 1).ToString(), FontFamily = Mono, FontSize = 13, Foreground = Brush(gutter),
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 1, 12, 1), Tag = "global gutter_foreground"
            });
            var code = colors.Line(lines[i].TrimEnd('\r'), "source.cs", i == selectWord.Line ? selectWord.Word : null);
            if (i == highlightLine)
                code.Inlines!.Add(new InlineUIContainer(new Border { Width = 2, Height = 16, Background = Brush(colors.Global("caret") ?? colors.Foreground), Tag = "global caret" }));
            Grid.SetColumn(code, 1);
            row.Children.Add(code);
            stack.Children.Add(row);
        }
        return new Border { Background = Brush(colors.Background), Child = stack, Tag = "global background" };
    }

    private static Control Diff(Highlighter colors)
    {
        var lines = new (string Mark, string Text, string Scope)[]
        {
            (" ", "        for (var i = 0; i < Times; i++)", ""),
            ("-", "            Console.WriteLine(\"Hello, \" + name);", "diff.deleted"),
            ("+", "            Console.WriteLine(\"Hello, \" + name + \"!\");", "diff.inserted"),
            ("+", "        Console.WriteLine(\"Done.\");", "diff.inserted"),
            (" ", "        return;", ""),
        };
        var stack = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
        foreach (var (mark, line, scope) in lines)
        {
            var baseScope = scope.Length == 0 ? "source.cs" : $"source.cs {scope}";
            var code = colors.Line(mark + " " + line, baseScope, null);
            var style = colors.Style(baseScope);
            var back = scope.Length == 0 ? null : style.Background;
            stack.Children.Add(new Border
            {
                Background = back is { } b ? Brush(b) : null, Padding = new Thickness(12, 0), Child = code,
                Tag = back != null && style.BackRule >= 0 ? $"rule {style.BackRule} background" : null
            });
        }
        return new Border { Background = Brush(colors.Background), Child = stack, Tag = "global background" };
    }

    // Turns code into colored text with the scheme's rules, the way Sublime's syntax highlighting would.
    private sealed partial class Highlighter(ThemeDocument scheme)
    {
        private static readonly HashSet<string> Control = ["for", "if", "else", "return", "while", "foreach", "using", "new"];
        private static readonly HashSet<string> Modifiers = ["public", "private", "static", "const", "readonly"];
        private static readonly HashSet<string> Types = ["int", "string", "void", "var", "bool"];
        private readonly IReadOnlyList<SchemeRule> _rules = scheme.ResolvedRules();
        private readonly Dictionary<string, (Rgba Foreground, Rgba? Background, string Style, int ForeRule, int BackRule)> _styles = [];

        public Rgba Background { get; } = scheme.Global("background") ?? new Rgba(255, 255, 255);
        public Rgba Foreground { get; } = scheme.Global("foreground") ?? new Rgba(0, 0, 0);
        public Rgba? Global(string name) => scheme.Global(name);

        // The best rule for each property, the later rule winning a tie, as in Sublime.
        // Also which rule gave the text and background colors, or -1.
        public (Rgba Foreground, Rgba? Background, string Style, int ForeRule, int BackRule) Style(string scope)
        {
            if (_styles.TryGetValue(scope, out var known)) return known;
            double fgScore = -1, bgScore = -1, styleScore = -1;
            Rgba? fg = null, bg = null;
            string? style = null;
            int foreRule = -1, backRule = -1;
            for (var i = 0; i < _rules.Count; i++)
            {
                var rule = _rules[i];
                var score = ScopeSelector.Score(rule.Scope, scope);
                if (score < 0) continue;
                if (rule.Foreground != null && score >= fgScore) (fgScore, fg, foreRule) = (score, rule.Foreground, i);
                if (rule.Background != null && score >= bgScore) (bgScore, bg, backRule) = (score, rule.Background, i);
                if (rule.FontStyle != null && score >= styleScore) (styleScore, style) = (score, rule.FontStyle);
            }
            return _styles[scope] = (fg ?? Foreground, bg, style ?? "", foreRule, backRule);
        }

        public TextBlock Line(string line, string baseScope, string? selectWord)
        {
            var block = new TextBlock { FontFamily = Mono, FontSize = 13, Margin = new Thickness(0, 1) };
            var selection = scheme.Global("selection");
            var selectionText = scheme.Global("selection_foreground");
            string? previous = null;
            var tokens = Token().Matches(line).Select(m => m.Value).ToList();
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                var next = tokens.Skip(i + 1).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
                var scope = $"{baseScope} {ScopeOf(token, previous, next)}".Trim();
                var (fg, bg, style, foreRule, _) = Style(scope);
                var run = new Run(token) { Foreground = Brush(fg) };
                run.SetValue(RunSourceProperty, foreRule >= 0 ? $"rule {foreRule}" : "global foreground");
                if (bg is { } b && !baseScope.Contains("diff.")) run.Background = Brush(b);
                if (style.Contains("italic")) run.FontStyle = FontStyle.Italic;
                if (style.Contains("bold")) run.FontWeight = FontWeight.Bold;
                if (style.Contains("underline")) run.TextDecorations = TextDecorations.Underline;
                if (token == selectWord && selection is { } s)
                {
                    run.Background = Brush(s);
                    run.SetValue(RunSourceProperty, "global selection");
                    if (selectionText is { } st) run.Foreground = Brush(st);
                }
                block.Inlines!.Add(run);
                if (!string.IsNullOrWhiteSpace(token)) previous = token;
            }
            return block;
        }

        private static string ScopeOf(string token, string? previous, string? next)
        {
            if (string.IsNullOrWhiteSpace(token)) return "";
            if (token.StartsWith("//")) return "comment.line.double-slash.cs";
            if (token.StartsWith('"')) return "string.quoted.double.cs";
            if (char.IsDigit(token[0])) return "constant.numeric.integer.decimal.cs";
            if (token == "class") return "keyword.declaration.class.cs storage.type.class.cs";
            if (Control.Contains(token)) return token == "using" ? "keyword.control.import.cs" : "keyword.control.cs";
            if (Modifiers.Contains(token)) return "storage.modifier.cs";
            if (Types.Contains(token)) return "storage.type.cs";
            if (token is "true" or "false" or "null") return "constant.language.cs";
            if (char.IsLetter(token[0]) || token[0] == '_')
            {
                if (previous == "class") return "entity.name.class.cs";
                if (next == "(") return previous != null && Types.Contains(previous) ? "entity.name.function.cs" : "variable.function.cs";
                if (char.IsUpper(token[0]) && next == ".") return "support.type.cs";
                if (previous != null && Types.Contains(previous)) return "variable.parameter.cs";
                return token == "Times" ? "variable.other.constant.cs" : "variable.other.cs";
            }
            if (token is "{" or "}") return "punctuation.section.block.cs";
            if (token is "(" or ")") return "punctuation.section.group.cs";
            if (token is ";" or "," or ".") return "punctuation.separator.cs";
            return "keyword.operator.cs";
        }

        [GeneratedRegex(@"//.*$|""(?:\\.|[^""\\])*""|\d+|[A-Za-z_]\w*|\s+|\+\+|<=|>=|==|.")]
        private static partial Regex Token();
    }
}

internal static class RgbaExtensions
{
    public static Rgba With(this Rgba color, double a) => color with { A = a };
}
