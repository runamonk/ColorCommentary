using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using ColorCommentary.Core;

namespace ColorCommentary;

internal sealed record PaletteChoice(DefaultTheme Theme, string Name, bool Use, bool Replacing);

// Picks a palette and a name for the new theme and color scheme made from it.
internal sealed class PaletteDialog : Window
{
    private readonly SublimeInstall _install;
    private readonly IReadOnlyList<DefaultTheme> _themes;
    private readonly TextBox _filter = new() { PlaceholderText = "Filter palettes" };
    private readonly ListBox _list = new() { Height = 360 };
    private readonly TextBox _name = new();
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    // Shown when the name is a theme this app made before, which is then replaced.
    private readonly TextBlock _replacing = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false, FontSize = 12 };
    private readonly CheckBox _use = new() { IsChecked = true };
    private readonly Button _ok = new() { Content = "Create", Classes = { "action", "primary" }, IsDefault = true };
    // The name last filled in for a palette; a name typed by hand isn't replaced.
    private string _suggested = "";

    private PaletteDialog(SublimeInstall install, IReadOnlyList<DefaultTheme> themes)
    {
        _install = install;
        _themes = themes;
        Title = "New theme from a palette";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        _use.Content = $"Switch {install.Name} to it";
        _error.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("AppErrorBrush"));
        Avalonia.Automation.AutomationProperties.SetName(_filter, "Filter palettes");
        Avalonia.Automation.AutomationProperties.SetName(_list, "Palettes");
        Avalonia.Automation.AutomationProperties.SetName(_name, "Name");

        _filter.TextChanged += (_, _) => Fill(Selected?.Name);
        _list.SelectionChanged += (_, _) =>
        {
            if (Selected is not { } palette) return;
            if (_name.Text is null or "" || _name.Text == _suggested) _name.Text = _suggested = Suggest(palette.Name);
            Check();
        };
        _name.TextChanged += (_, _) => Check();
        _ok.Click += (_, _) =>
        {
            if (Selected is { } palette && DefaultThemes.Problem(_install, _name.Text ?? "") == null)
                Close(new PaletteChoice(palette, (_name.Text ?? "").Trim(), _use.IsChecked == true, _replacing.IsVisible));
        };
        var cancel = new Button { Content = "Cancel", Classes = { "action", "quiet" }, IsCancel = true };
        cancel.Click += (_, _) => Close();

        var border = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = _list };
        border.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("AppLineBrush"));
        Content = new StackPanel
        {
            Margin = new Thickness(24), Spacing = 10,
            Children =
            {
                new TextBlock { TextWrapping = TextWrapping.Wrap,
                    Text = $"Makes a UI theme and a matching color scheme, saved in {install.UserFolder}. Both are yours to change afterwards." },
                _filter, border,
                new TextBlock { Text = "Name", Opacity = 0.75 }, _name, _error, _replacing, _use,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
                    Children = { cancel, _ok } }
            }
        };
        Opened += (_, _) =>
        {
            Fill(null);
            _filter.Focus();
        };
    }

    // Null when cancelled.
    public static Task<PaletteChoice?> Ask(Window owner, SublimeInstall install, IReadOnlyList<DefaultTheme> themes) =>
        new PaletteDialog(install, themes).ShowDialog<PaletteChoice?>(owner);

    private DefaultTheme? Selected => (_list.SelectedItem as ListBoxItem)?.Tag as DefaultTheme;

    private void Fill(string? select)
    {
        var filter = (_filter.Text ?? "").Trim();
        _list.Items.Clear();
        foreach (var theme in _themes.Where(t => filter.Length == 0 || t.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                     || t.Author.Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
            _list.Items.Add(new ListBoxItem { Tag = theme, Content = Row(theme) });
        _list.SelectedItem = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => ((DefaultTheme)i.Tag!).Name == select)
            ?? _list.Items.OfType<ListBoxItem>().FirstOrDefault();
        Check();
    }

    // A sample of the palette on its own background, then its name and who made it.
    private static Control Row(DefaultTheme theme)
    {
        IBrush Brush(string key) => new SolidColorBrush(Color.Parse(theme.Colors[key]));
        var sample = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        sample.Children.Add(new TextBlock { Text = "Aa", Foreground = Brush("base05"), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 4, 0) });
        foreach (var key in new[] { "base08", "base09", "base0A", "base0B", "base0C", "base0D", "base0E", "base0F" })
            sample.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = Brush(key) });
        var swatch = new Border { Background = Brush("base00"), BorderBrush = Brush("base02"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 5), Width = 150, Child = sample };
        var about = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
            Children =
            {
                new TextBlock { Text = theme.Name, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = (theme.Dark ? "Dark" : "Light") + (theme.Author.Length > 0 ? " · " + theme.Author : ""),
                    FontSize = 11, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis }
            }
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        row.Children.Add(swatch);
        Grid.SetColumn(about, 1);
        row.Children.Add(about);
        return row;
    }

    private string Suggest(string name)
    {
        var suggestion = name;
        for (var n = 2; DefaultThemes.Problem(_install, suggestion) != null && n < 100; n++) suggestion = $"{name} {n}";
        return suggestion;
    }

    private void Check()
    {
        var why = Selected == null ? "Pick a palette." : DefaultThemes.Problem(_install, _name.Text ?? "");
        _error.Text = why;
        _error.IsVisible = why != null && (_name.Text ?? "").Trim().Length > 0;
        var replacing = why == null && DefaultThemes.Replaceable(_install, _name.Text ?? "");
        _replacing.Text = $"Replaces the {(_name.Text ?? "").Trim()} this app made before, with the newest look. A .bak copy of each file is kept.";
        _replacing.IsVisible = replacing;
        _ok.Content = replacing ? "Replace" : "Create";
        _ok.IsEnabled = why == null;
    }
}
