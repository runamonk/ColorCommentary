using ColorCommentary.Core;

namespace ColorCommentary.Tests;

public class VariableNotesTests
{
    [Theory]
    [InlineData(ThemeKind.UiTheme, Section.Variables, "quick_panel_path_fg-selected-match", "Matching letters in the highlighted row's path.")]
    [InlineData(ThemeKind.UiTheme, Section.Variables, "base_hue", "The gray most of Sublime Text's window is built from: side bar, tabs, panels.")]
    [InlineData(ThemeKind.ColorScheme, Section.Globals, "line_highlight", "Background of the line the cursor is on, when highlight_line is on.")]
    [InlineData(ThemeKind.ColorScheme, Section.Rules, "foreground", "Text color for the code this rule matches.")]
    public void KnownNamesGetAWrittenNote(ThemeKind kind, Section section, string key, string note) =>
        Assert.Equal(note, VariableNotes.Describe(kind, section, key));

    [Theory]
    [InlineData("my_thing_bg-hover", "Background of the my thing, when the mouse is over it.")]
    [InlineData("sidebar_widget_label_color", "Text color of the side bar widget.")]
    [InlineData("glow", "Glow.")]
    public void UnknownThemeVariablesArePiecedTogetherFromTheirName(string key, string note) =>
        Assert.Equal(note, VariableNotes.Describe(ThemeKind.UiTheme, Section.Variables, key));

    [Fact]
    public void ASchemesOwnColorSaysWhereItIsUsed() =>
        Assert.Equal("A color this scheme names once and uses elsewhere as var(pink). Change it here to change it everywhere.",
            VariableNotes.Describe(ThemeKind.ColorScheme, Section.Variables, "pink"));
}
