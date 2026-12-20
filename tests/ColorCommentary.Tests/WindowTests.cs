using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ColorCommentary.Core;

[assembly: AvaloniaTestApplication(typeof(ColorCommentary.Tests.TestApplication))]
// All UI tests share one dispatcher.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ColorCommentary.Tests;

public static class TestApplication
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class WindowTests : IDisposable
{
    private readonly TestInstall _sublime = new();
    private readonly string _data = Path.Combine(Path.GetTempPath(), "cc-window-" + Guid.NewGuid().ToString("N")[..8]);

    public WindowTests()
    {
        _sublime.BuiltIn("Default", ("Preferences.sublime-settings", """{ "theme": "Merge Dark.sublime-theme" }"""));
        _sublime.BuiltIn("Theme - Merge",
            ("Merge Dark.sublime-theme", """{ "variables": { "header_bg": "#202020", "header_fg": "var(--foreground)", "font_face": "system" }, "rules": [] }"""),
            ("Diff - Merge Dark.sublime-settings", """{ "color_scheme": "Night.sublime-color-scheme" }"""));
        _sublime.BuiltIn("Color Scheme - Default",
            ("Night.sublime-color-scheme", """{ "globals": { "background": "#101820", "foreground": "#e0e0e0" }, "rules": [ { "scope": "comment", "foreground": "#808080" } ] }"""));
        Directory.CreateDirectory(_data);
        new CommentarySettings(MergeFolder: _sublime.Program, TextFolder: Path.Combine(_data, "nowhere")).Save(Path.Combine(_data, "settings.json"));
        Program.DataFolder = _data;
    }

    private static T Find<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;

    private static TextBox Box(Window window, string key) =>
        Find<StackPanel>(window, "RowsPanel").Children.OfType<Grid>().Select(g => g.Children.OfType<TextBox>().First())
            .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == key);

    private static void Settle()
    {
        // The swatches catch up a moment after typing.
        using var wait = new CancellationTokenSource(300);
        Dispatcher.UIThread.MainLoop(wait.Token);
    }

    [AvaloniaFact]
    public void EditingAThemeShowsStraightAwayAndSavesAsYourOwn()
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Merge Dark   (in use)", (Find<ComboBox>(window, "ThemeBox").SelectedItem as ComboBoxItem)?.Content);
        Assert.Equal("Night", (Find<ComboBox>(window, "SchemeBox").SelectedItem as ComboBoxItem)?.Content);
        // Not found, so it can't be picked.
        Assert.False(((ComboBoxItem)Find<ComboBox>(window, "ProductBox").Items[1]!).IsEnabled);

        var header = Box(window, "header_bg");
        header.Text = "color(#202020 l(+ 20%))";
        Settle();
        Assert.True(Find<Button>(window, "RevertButton").IsEnabled);
        Assert.Equal("Save as…", Find<Button>(window, "SaveButton").Content);
        Assert.True(Find<Button>(window, "SaveButton").IsEnabled);
        Assert.False(Find<Button>(window, "UseButton").IsEnabled);
        Assert.Contains("unsaved", (string)((ComboBoxItem)Find<ComboBox>(window, "ThemeBox").SelectedItem!).Content!);

        // A mistake shows on the box, and the rest carries on.
        header.Text = "color(#202020 l(+ 20%)";
        Settle();
        Assert.Equal(Brush("AppErrorBrush"), header.BorderBrush);
        header.Text = "#335577";
        Settle();
        Assert.NotEqual(Brush("AppErrorBrush"), header.BorderBrush);

        // Saved as your own, then changed again and saved in place.
        var doc = ThemeDocument.Load(_sublime.Install, "Merge Dark.sublime-theme");
        doc.Entries.Single(e => e.Key == "header_bg").Expression = "#335577";
        ThemeWriter.SaveAs(doc, "Merge Blue");
        Find<Button>(window, "RevertButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        _sublime.Install.Refresh();
        window.KeyPress(Avalonia.Input.Key.F5, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.F5, null);
        var themes = Find<ComboBox>(window, "ThemeBox");
        themes.SelectedItem = themes.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag! == "Merge Blue.sublime-theme");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Merge Blue   (yours)", ((ComboBoxItem)themes.SelectedItem).Content);
        Assert.Equal("Save", Find<Button>(window, "SaveButton").Content);
        Box(window, "header_fg").Text = "#ffffff";
        Settle();
        Assert.True(Find<Button>(window, "SaveButton").IsEnabled);
        Find<Button>(window, "SaveButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var saved = SublimeJson.ParseObject(File.ReadAllText(_sublime.User("Merge Blue.sublime-theme")));
        Assert.Equal("#ffffff", saved["variables"]!["header_fg"]!.GetValue<string>());

        // Use switches Merge to it, keeping its other settings.
        Assert.True(Find<Button>(window, "UseButton").IsEnabled);
        Find<Button>(window, "UseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Merge Blue.sublime-theme", ThemeWriter.CurrentTheme(_sublime.Install));
        Assert.Equal("Merge Blue   (in use, yours)", ((ComboBoxItem)themes.SelectedItem!).Content);
        window.Close();
    }

    [AvaloniaFact]
    public void TheWindowComesBackWhereAndHowBigItWas()
    {
        var window = new MainWindow();
        window.Show();
        window.Position = new PixelPoint(120, 90);
        window.Width = 1300;
        window.Height = 700;
        Dispatcher.UIThread.RunJobs();
        window.Close();
        var saved = CommentarySettings.Read(Path.Combine(_data, "settings.json"));
        Assert.Equal((120, 90, 1300d, 700d), (saved.WindowX, saved.WindowY, saved.WindowWidth, saved.WindowHeight));

        var again = new MainWindow();
        again.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new PixelPoint(120, 90), again.Position);
        Assert.Equal(new Size(1300, 700), again.ClientSize);
        again.Close();
    }

    [AvaloniaFact]
    public void ColorSchemesListTheirGlobalsAndRules()

    {
        var window = new MainWindow();
        window.Show();
        Find<ComboBox>(window, "KindBox").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Night   (in use)", (Find<ComboBox>(window, "ThemeBox").SelectedItem as ComboBoxItem)?.Content);
        Assert.False(Find<Grid>(window, "SchemeRow").IsVisible);
        var headings = Find<StackPanel>(window, "RowsPanel").Children.OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Equal(["GLOBALS", "NOT IN THIS THEME YET  ·  give one a value and save to add it", "RULES"], headings);
        Assert.NotNull(window.CaptureRenderedFrame());
        window.Close();
    }

    [AvaloniaFact]
    public void ClickingThePreviewFindsWhereThatColorIsSet()
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        // Even when the filter hides it.
        Find<TextBox>(window, "FilterBox").Text = "font";
        Dispatcher.UIThread.RunJobs();
        var host = Find<Border>(window, "PreviewHost");
        window.UpdateLayout();

        var header = host.GetVisualDescendants().OfType<Border>().First(b => b.Tag as string == "var header_bg");
        var headerAt = header.TranslatePoint(new Point(header.Bounds.Width / 2, 3), window)!.Value;
        // Hovering outlines it and says what it is.
        window.MouseMove(headerAt);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Find<Border>(window, "HoverBox").IsVisible);
        Assert.StartsWith("header_bg\n", ToolTip.GetTip(host) as string);
        window.MouseDown(headerAt, Avalonia.Input.MouseButton.Left);
        window.MouseUp(headerAt, Avalonia.Input.MouseButton.Left);
        Settle();
        Assert.Equal("", Find<TextBox>(window, "FilterBox").Text);
        Assert.True(Box(window, "header_bg").IsFocused);
        Assert.StartsWith("header_bg: ", Find<TextBlock>(window, "StatusText").Text);

        // The open tab's edges can be pointed at on their own, even before the theme sets them.
        var edge = host.GetVisualDescendants().OfType<Border>().Last(b => b.Tag as string == "var repository_tab_selected_edge");
        var edgeAt = edge.TranslatePoint(new Point(edge.Bounds.Width / 2, edge.Bounds.Height / 2), window)!.Value;
        window.MouseMove(edgeAt);
        Dispatcher.UIThread.RunJobs();
        Assert.StartsWith("repository_tab_selected_edge\n", ToolTip.GetTip(host) as string);
        Assert.Contains("Click to add it", ToolTip.GetTip(host) as string);
        window.MouseDown(edgeAt, Avalonia.Input.MouseButton.Left);
        window.MouseUp(edgeAt, Avalonia.Input.MouseButton.Left);
        Settle();
        Assert.True(Box(window, "repository_tab_selected_edge").IsFocused);

        // In a color scheme, a piece of code finds the rule that colors it.
        Find<ComboBox>(window, "KindBox").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var comment = host.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Inlines?.OfType<Avalonia.Controls.Documents.Run>().FirstOrDefault()?.Text?.StartsWith("//") == true);
        var commentAt = comment.TranslatePoint(new Point(4, comment.Bounds.Height / 2), window)!.Value;
        window.MouseDown(commentAt, Avalonia.Input.MouseButton.Left);
        window.MouseUp(commentAt, Avalonia.Input.MouseButton.Left);
        Settle();
        Assert.StartsWith("comment · foreground: ", Find<TextBlock>(window, "StatusText").Text);
        Assert.Equal("#808080", (window.FocusManager?.GetFocusedElement() as TextBox)?.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void NewMakesAThemeAndSchemeFromAPaletteAndSwitchesToThem()
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Find<Button>(window, "NewButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var dialog = window.OwnedWindows.OfType<PaletteDialog>().Single();
        var filter = dialog.GetVisualDescendants().OfType<TextBox>().First();
        filter.Text = "storm";
        Dispatcher.UIThread.RunJobs();
        var list = dialog.GetVisualDescendants().OfType<ListBox>().Single();
        Assert.Equal("Tokyo Night Storm", ((DefaultTheme)((ListBoxItem)list.SelectedItem!).Tag!).Name);
        var name = dialog.GetVisualDescendants().OfType<TextBox>().ElementAt(1);
        Assert.Equal("Tokyo Night Storm 2", name.Text);
        var create = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Create");
        Assert.True(create.IsEnabled);
        create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.True(File.Exists(_sublime.User("Tokyo Night Storm 2.sublime-theme")));
        Assert.Equal("Tokyo Night Storm 2.sublime-theme", ThemeWriter.CurrentTheme(_sublime.Install));
        Assert.Equal("Tokyo Night Storm 2.sublime-color-scheme", ThemeWriter.SchemeFor(_sublime.Install, "Tokyo Night Storm 2.sublime-theme"));
        Assert.Equal("Tokyo Night Storm 2   (in use, yours)", (Find<ComboBox>(window, "ThemeBox").SelectedItem as ComboBoxItem)?.Content);
        window.Close();
    }

    [AvaloniaFact]
    public void ADefaultThemeIsNotSavedInPlaceOutsideDev()
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var themes = Find<ComboBox>(window, "ThemeBox");
        themes.SelectedItem = themes.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag! == "Nord.sublime-theme");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Save as…", Find<Button>(window, "SaveButton").Content);
        Assert.True(Find<Button>(window, "SaveButton").IsVisible);
        Assert.False(Find<SplitButton>(window, "SaveMenuButton").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void InDevADefaultThemeCanBeSavedBackToItsJsonFile()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cc-themes-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        try
        {
            JsonObject Colors()
            {
                var colors = new JsonObject();
                foreach (var key in Palette.Keys) colors[key] = "#808080";
                return colors;
            }
            var merge = new JsonObject { ["extends"] = "Merge Dark.sublime-theme", ["variables"] = Colors(), ["rules"] = new JsonArray() };
            merge["variables"]!["accent"] = "#123456";
            var root = new JsonObject
            {
                ["name"] = "Mine", ["author"] = "me", ["variant"] = "dark", ["colors"] = Colors(),
                ["scheme"] = new JsonObject { ["variables"] = Colors(), ["globals"] = new JsonObject { ["background"] = "var(base00)" }, ["rules"] = new JsonArray() },
                ["text"] = new JsonObject { ["extends"] = "Default Dark.sublime-theme", ["variables"] = Colors(), ["rules"] = new JsonArray() },
                ["merge"] = merge
            };
            File.WriteAllText(Path.Combine(folder, "Mine.json"), SublimeJson.Write(root));

            var window = new MainWindow(folder);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var themes = Find<ComboBox>(window, "ThemeBox");
            themes.SelectedItem = themes.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag! == "Mine.sublime-theme");
            Dispatcher.UIThread.RunJobs();
            var split = Find<SplitButton>(window, "SaveMenuButton");
            Assert.True(split.IsVisible);
            Assert.False(Find<Button>(window, "SaveButton").IsVisible);
            Assert.Equal("Save as…", split.Content);
            var item = ((MenuFlyout)split.Flyout!).Items.OfType<MenuItem>().Single();
            Assert.Equal("Save default", item.Header);
            Assert.False(item.IsEnabled);

            Box(window, "accent").Text = "#abcdef";
            Settle();
            Assert.True(item.IsEnabled);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            var saved = SublimeJson.ParseObject(File.ReadAllText(Path.Combine(folder, "Mine.json")));
            Assert.Equal("#abcdef", saved["merge"]!["variables"]!["accent"]!.GetValue<string>());
            Assert.StartsWith("Saved Mine.json", Find<TextBlock>(window, "StatusText").Text);
            Assert.Contains("#abcdef", File.ReadAllText(Path.Combine(_sublime.Data, "Packages", "ColorCommentary", "Mine.sublime-theme")));
            window.Close();
        }
        finally { Directory.Delete(folder, true); }
    }

    private static IBrush? Brush(string key) =>
        Application.Current!.TryGetResource(key, Application.Current.ActualThemeVariant, out var value) ? value as IBrush : null;

    public void Dispose()
    {
        _sublime.Dispose();
        try { Directory.Delete(_data, true); }
        catch (IOException) { }
    }
}
