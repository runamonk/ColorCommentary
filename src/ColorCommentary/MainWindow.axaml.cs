using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ColorCommentary.Core;

namespace ColorCommentary;

public partial class MainWindow : Window
{
    private static string SettingsPath => Path.Combine(Program.DataFolder, "settings.json");
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");

    private readonly ThemeCatalog _themes = new(Program.DataFolder);
    private readonly string? _defaultsFolder;
    private readonly Dictionary<SublimeProduct, SublimeInstall?> _installs = [];
    // Documents with unsaved edits stay here while you look at others, keyed by program and file name.
    private readonly Dictionary<string, ThemeDocument> _open = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Row> _rows = [];
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private CommentarySettings _settings = CommentarySettings.Read(SettingsPath);
    private SublimeInstall? _install;
    private ThemeDocument? _doc;
    // The color scheme a UI theme is previewed with.
    private ThemeDocument? _scheme;
    private bool _filling;
    private bool _quitting;
    // Where the window was before it was maximized, to come back to.
    private PixelPoint? _normalPosition;
    private Size _normalSize;

    private sealed record Row(Entry Entry, Button Pick, Border Swatch, TextBlock Label, TextBox Box, Button Revert);

    public MainWindow() : this(DefaultThemes.FindFolder(AppContext.BaseDirectory)) { }

    internal MainWindow(string? defaultsFolder)
    {
        _defaultsFolder = defaultsFolder;
        InitializeComponent();
        try { _themes.Reload(_settings.ColorTheme); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        { Log("Couldn't read themes.json, so the built-in themes are used: " + e.Message); }
        RestoreWindowBounds();
        Opened += (_, _) =>
        {
            AppThemes.ApplyTitleBar(this, _themes.Resolve(_settings));
            if (WindowState == WindowState.Normal)
            {
                _normalPosition = Position;
                _normalSize = ClientSize;
            }
        };
        PositionChanged += (_, _) =>
        {
            if (IsVisible && WindowState == WindowState.Normal) _normalPosition = Position;
        };
        SizeChanged += (_, e) =>
        {
            if (IsVisible && WindowState == WindowState.Normal) _normalSize = e.NewSize;
        };
        Closing += OnClosing;
        _refresh.Tick += (_, _) =>
        {
            _refresh.Stop();
            RefreshColors();
        };
        ProductBox.SelectionChanged += (_, _) => { if (!_filling) ShowProduct(); };
        KindBox.SelectionChanged += (_, _) =>
        {
            if (_filling) return;
            Save(_settings with { LastWasScheme = KindBox.SelectedIndex == 1 });
            FillThemes(null);
        };
        ThemeBox.SelectionChanged += (_, _) => { if (!_filling && ThemeBox.SelectedItem is ComboBoxItem { Tag: string file }) Open(file); };
        SchemeBox.SelectionChanged += (_, _) =>
        {
            if (_filling || SchemeBox.SelectedItem is not ComboBoxItem { Tag: string file } || _install == null) return;
            _scheme = Document(file);
            RefreshColors();
        };
        FilterBox.TextChanged += (_, _) => BuildRows();
        ChangedOnly.IsCheckedChanged += (_, _) => BuildRows();
        OwnOnly.IsCheckedChanged += (_, _) => BuildRows();
        PreviewHost.AddHandler(PointerPressedEvent, (_, e) => FindFromPreview(e), RoutingStrategies.Tunnel);
        PreviewHost.AddHandler(PointerMovedEvent, (_, e) => ShowHotspot(e), RoutingStrategies.Tunnel);
        PreviewHost.PointerExited += (_, _) => HideHotspot();
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.F5) Reload();
            else if (e.Key == Avalonia.Input.Key.S && e.KeyModifiers == KeyModifiers.Control && _doc is { IsYours: true, Changed: true }) Save_Click(null, new RoutedEventArgs());
            else if (e.Key == Avalonia.Input.Key.F && e.KeyModifiers == KeyModifiers.Control) FilterBox.Focus();
        };
        ApplyTheme();
        FindInstalls();
        InitializeAppUpdates();
    }

    private void FindInstalls()
    {
        _installs[SublimeProduct.Merge] = SublimeInstall.Find(SublimeProduct.Merge, _settings.MergeFolder);
        _installs[SublimeProduct.Text] = SublimeInstall.Find(SublimeProduct.Text, _settings.TextFolder);
        ApplyDefaults();
        _filling = true;
        ProductBox.Items.Clear();
        foreach (var product in new[] { SublimeProduct.Merge, SublimeProduct.Text })
        {
            var found = _installs[product] != null;
            var name = product == SublimeProduct.Merge ? "Sublime Merge" : "Sublime Text";
            ProductBox.Items.Add(new ComboBoxItem { Content = found ? name : name + " (not found)", Tag = product, IsEnabled = found });
        }
        var last = Enum.TryParse<SublimeProduct>(_settings.LastProduct, out var p) ? p : SublimeProduct.Merge;
        if (_installs[last] == null) last = _installs[SublimeProduct.Merge] != null ? SublimeProduct.Merge : SublimeProduct.Text;
        ProductBox.SelectedIndex = last == SublimeProduct.Merge ? 0 : 1;
        KindBox.SelectedIndex = _settings.LastWasScheme ? 1 : 0;
        _filling = false;
        ShowProduct();
    }

    // Writes the default themes into each program's ColorCommentary package.
    private void ApplyDefaults()
    {
        IReadOnlyList<DefaultTheme> themes;
        try { themes = DefaultThemes.Load(_defaultsFolder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            Log("Couldn't read the default themes: " + e.Message);
            return;
        }
        var backups = Path.Combine(Program.DataFolder, "backups", DateTime.Now.ToString("yyyy-MM-dd HHmmss"));
        foreach (var install in _installs.Values.OfType<SublimeInstall>())
        {
            try
            {
                var backup = Path.Combine(backups, install.Name);
                if (DefaultThemes.MoveUserCopies(install, themes, backup) is var moved and > 0)
                    Log($"Moved {moved} old copies of the default themes out of {install.Name}'s User folder to {backup}.");
                DefaultThemes.Materialize(install, themes);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            { Log($"Couldn't install the default themes for {install.Name}: {e.Message}"); }
        }
    }

    private void ShowProduct()
    {
        var product = ProductBox.SelectedItem is ComboBoxItem { Tag: SublimeProduct p } ? p : SublimeProduct.Merge;
        _install = _installs.GetValueOrDefault(product);
        if (_install == null)
        {
            ClearDocument("Neither Sublime Merge nor Sublime Text was found. Point to them in Settings.");
            return;
        }
        Save(_settings with { LastProduct = product.ToString() });
        FillThemes(null);
    }

    private ThemeKind Kind => KindBox.SelectedIndex == 1 ? ThemeKind.ColorScheme : ThemeKind.UiTheme;

    private string OpenKey(string fileName) => $"{_install?.Product}|{fileName}";

    private IEnumerable<string> Files(ThemeKind kind)
    {
        var extension = ThemeWriter.Extension(kind);
        return _install!.Resources.Select(r => r.Name).Where(n => n.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase);
    }

    // Fills the theme list and opens one: the one asked for, else the one in use.
    private void FillThemes(string? select)
    {
        if (_install == null) return;
        var current = ThemeWriter.CurrentTheme(_install);
        var inUse = Kind == ThemeKind.UiTheme ? current : ThemeWriter.SchemeFor(_install, current);
        select ??= inUse;
        _filling = true;
        ThemeBox.Items.Clear();
        foreach (var file in Files(Kind))
            ThemeBox.Items.Add(new ComboBoxItem { Content = ThemeLabel(file, inUse), Tag = file });
        var item = ThemeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag!, select, StringComparison.OrdinalIgnoreCase))
            ?? ThemeBox.Items.OfType<ComboBoxItem>().FirstOrDefault();
        ThemeBox.SelectedItem = item;
        _filling = false;
        if (item?.Tag is string chosen) Open(chosen);
        else ClearDocument($"{_install.Name} has no {(Kind == ThemeKind.UiTheme ? "app themes" : "code themes")}.");
    }

    // Marks the one in use, your own, and ones with unsaved changes.
    private string ThemeLabel(string file, string? inUse)
    {
        var label = Path.GetFileNameWithoutExtension(file);
        var notes = new List<string>();
        if (string.Equals(file, inUse, StringComparison.OrdinalIgnoreCase)) notes.Add("in use");
        if (_install!.Named(file) is { Count: > 0 } sources && sources.All(s => s.Origin == Origin.User)) notes.Add("yours");
        if (_open.TryGetValue(OpenKey(file), out var open) && open.Changed) notes.Add("unsaved");
        return notes.Count == 0 ? label : $"{label}   ({string.Join(", ", notes)})";
    }

    // An open document keeps its edits; otherwise it's read fresh.
    private ThemeDocument? Document(string file)
    {
        if (_open.TryGetValue(OpenKey(file), out var open)) return open;
        try
        {
            var document = ThemeDocument.Load(_install!, file);
            _open[OpenKey(file)] = document;
            return document;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            Log($"Couldn't read {file}: {e.Message}");
            return null;
        }
    }

    private void Open(string file)
    {
        // Unchanged documents needn't be kept.
        foreach (var key in _open.Where(o => !o.Value.Changed).Select(o => o.Key).ToList()) _open.Remove(key);
        _doc = Document(file);
        if (_doc == null)
        {
            ClearDocument($"Couldn't read {file}.");
            return;
        }
        SchemeRow.IsVisible = _doc.Kind == ThemeKind.UiTheme;
        ThemeCaption.Text = _doc.Kind == ThemeKind.UiTheme ? "App theme" : "Code theme";
        OwnOnly.IsVisible = _doc.Extends != null;
        if (_doc.Kind == ThemeKind.UiTheme) FillSchemes();
        else _scheme = null;
        AboutText.Text = About(_doc);
        BuildRows();
    }

    private void FillSchemes()
    {
        var schemes = Files(ThemeKind.ColorScheme).ToList();
        var pick = ThemeWriter.SchemeFor(_install!, _doc!.FileName)
            ?? schemes.FirstOrDefault(s => s.StartsWith("Mariana", StringComparison.OrdinalIgnoreCase)) ?? schemes.FirstOrDefault();
        _filling = true;
        SchemeBox.Items.Clear();
        foreach (var scheme in schemes) SchemeBox.Items.Add(new ComboBoxItem { Content = Path.GetFileNameWithoutExtension(scheme), Tag = scheme });
        SchemeBox.SelectedItem = SchemeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag! == pick);
        _filling = false;
        _scheme = pick == null ? null : Document(pick);
    }

    private static string About(ThemeDocument doc)
    {
        var where = string.Join(", then ", doc.Sources.Select(s => s.Origin switch
        {
            Origin.User => "your User folder",
            Origin.BuiltIn => $"built in ({s.Package})",
            _ => $"the {s.Package} package"
        }));
        var extends = doc.Extends == null ? "" : $" It builds on {Path.GetFileNameWithoutExtension(doc.Extends)}; dimmed names come from there.";
        var saving = doc.IsYours ? " Save writes your changes into it." : " It isn't yours, so Save as makes your own copy in the User folder.";
        return $"From {where}.{extends}{saving}";
    }

    private void ClearDocument(string message)
    {
        _doc = null;
        _scheme = null;
        _rows.Clear();
        RowsPanel.Children.Clear();
        AboutText.Text = message;
        PreviewHost.Child = null;
        UpdateButtons();
    }

    private void BuildRows()
    {
        _rows.Clear();
        RowsPanel.Children.Clear();
        if (_doc == null) return;
        var filter = FilterBox.Text?.Trim() ?? "";
        Section? section = null;
        var placeholders = false;
        foreach (var entry in _doc.Entries)
        {
            if (ChangedOnly.IsChecked == true && !entry.Changed) continue;
            if (OwnOnly.IsChecked == true && entry.Inherited && !entry.Changed) continue;
            if (filter.Length > 0 && !entry.Label.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !entry.Key.Contains(filter, StringComparison.OrdinalIgnoreCase) && !entry.Expression.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !VariableNotes.Describe(_doc.Kind, entry.Section, entry.Key).Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;
            if (entry.Section != section)
            {
                section = entry.Section;
                RowsPanel.Children.Add(new TextBlock
                {
                    Text = section switch { Section.Globals => "GLOBALS", Section.Rules => "RULES", _ => "VARIABLES" },
                    FontSize = 12, FontWeight = FontWeight.SemiBold, Margin = new Thickness(2, RowsPanel.Children.Count == 0 ? 4 : 16, 0, 6)
                });
                placeholders = false;
            }
            if (entry.Placeholder && !placeholders)
            {
                placeholders = true;
                RowsPanel.Children.Add(new TextBlock
                {
                    Text = "NOT IN THIS THEME YET  ·  give one a value and save to add it",
                    FontSize = 12, FontWeight = FontWeight.SemiBold, Opacity = 0.6, Margin = new Thickness(2, 16, 0, 6)
                });
            }
            RowsPanel.Children.Add(BuildRow(entry));
        }
        if (_rows.Count == 0)
            RowsPanel.Children.Add(new TextBlock { Text = "Nothing matches.", Opacity = 0.65, Margin = new Thickness(2, 8) });
        RefreshColors();
    }

    private Grid BuildRow(Entry entry)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("220,34,190,*,30"), Margin = new Thickness(0, 2) };
        var swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1) };
        swatch.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("AppLineBrush"));
        // Fonts, options and half-expressions get no swatch.
        var pick = new Button { Classes = { "quiet" }, Padding = new Thickness(3), Content = swatch, IsVisible = entry.IsColor,
            VerticalAlignment = VerticalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(pick, "Pick a color for " + entry.Key);
        var label = new TextBlock
        {
            Text = entry.Section == Section.Rules ? $"{entry.Label}  ·  {entry.Key}" : entry.Key,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0, 8, 0),
            Opacity = entry.Inherited || entry.Placeholder ? 0.6 : 1,
            FontStyle = entry.Placeholder ? FontStyle.Italic : FontStyle.Normal,
        };
        ToolTip.SetTip(label, entry.Section == Section.Rules
            ? $"{entry.Label}\nScope: {((System.Text.Json.Nodes.JsonObject)_doc!.Rules[entry.Rule]!)["scope"]}\n{entry.Key}"
            : entry.Inherited ? $"{entry.Key}\nFrom {Path.GetFileNameWithoutExtension(_doc!.Extends)}" : entry.Key);
        // What it's for, in plain words, on the left.
        var note = new TextBlock
        {
            Text = VariableNotes.Describe(_doc!.Kind, entry.Section, entry.Key),
            FontSize = 11.5, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 10, 0),
        };
        var box = new TextBox { Text = entry.Expression, FontFamily = Mono, FontSize = 12, MinHeight = 28, Padding = new Thickness(8, 4), VerticalAlignment = VerticalAlignment.Center,
            PlaceholderText = entry.Placeholder ? $"not set  ·  e.g. {entry.Hint}" : null };
        Avalonia.Automation.AutomationProperties.SetName(box, entry.Key);
        var revert = new Button { Content = "↺", Classes = { "quiet" }, Padding = new Thickness(6, 2), IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(revert, entry.Placeholder ? "Leave it out" : "Back to " + entry.Original);
        box.TextChanged += (_, _) =>
        {
            if (box.Text == entry.Expression) return;
            entry.Expression = box.Text ?? "";
            _refresh.Stop();
            _refresh.Start();
        };
        revert.Click += (_, _) => box.Text = entry.Original;
        pick.Click += (_, _) => ShowPicker(entry, pick, box);
        Grid.SetColumn(pick, 1);
        Grid.SetColumn(label, 2);
        Grid.SetColumn(box, 3);
        Grid.SetColumn(revert, 4);
        grid.Children.Add(note);
        grid.Children.Add(pick);
        grid.Children.Add(label);
        grid.Children.Add(box);
        grid.Children.Add(revert);
        _rows.Add(new Row(entry, pick, swatch, label, box, revert));
        return grid;
    }

    private void ShowPicker(Entry entry, Button pick, TextBox box)
    {
        var start = _doc!.TryColor(entry.Unset ? entry.Hint : entry.Expression, out var current, out _) ? current : new Rgba(128, 128, 128);
        var view = new ColorView
        {
            Color = ToColor(start), IsAlphaEnabled = true, IsColorPaletteVisible = false, Width = 360, Height = 420,
        };
        view.ColorChanged += (_, e) => box.Text = new Rgba(e.NewColor.R, e.NewColor.G, e.NewColor.B, e.NewColor.A / 255.0).ToHex();
        var note = new TextBlock
        {
            Text = "Picking a color replaces the expression with that color. ↺ puts the old one back.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7, MaxWidth = 360, Margin = new Thickness(0, 8, 0, 0)
        };
        var flyout = new Flyout { Content = new StackPanel { Children = { view, note } }, Placement = PlacementMode.RightEdgeAlignedTop };
        flyout.ShowAt(pick);
    }

    internal static Color ToColor(Rgba c)
    {
        c = c.Clamped;
        return Color.FromArgb((byte)Math.Round(c.A * 255), (byte)Math.Round(c.R), (byte)Math.Round(c.G), (byte)Math.Round(c.B));
    }

    // Works every swatch out again (one edit can change many through var()) and redraws the preview.
    private void RefreshColors()
    {
        if (_doc == null) return;
        if (_doc.Kind == ThemeKind.UiTheme) _doc.SchemeValues = _scheme?.ThemeValues() ?? new Dictionary<string, string>();
        foreach (var row in _rows)
        {
            var entry = row.Entry;
            if (entry.Unset)
            {
                row.Swatch.Background = null;
                row.Box.ClearValue(TextBox.BorderBrushProperty);
                ToolTip.SetTip(row.Box, "Not in this theme. Type a value and save to add it.");
            }
            else if (_doc.TryColor(entry.Expression, out var color, out var error))
            {
                row.Swatch.Background = new SolidColorBrush(ToColor(color));
                row.Box.ClearValue(TextBox.BorderBrushProperty);
                ToolTip.SetTip(row.Box, color.ToHex());
            }
            else
            {
                row.Swatch.Background = null;
                // Fonts and half-expressions aren't colors, and needn't be.
                if (entry.IsColor) row.Box.Bind(TextBox.BorderBrushProperty, new DynamicResourceExtension("AppErrorBrush"));
                else row.Box.ClearValue(TextBox.BorderBrushProperty);
                ToolTip.SetTip(row.Box, entry.IsColor ? error : "Not a color");
            }
            row.Revert.IsVisible = entry.Changed;
            row.Label.FontWeight = entry.Changed ? FontWeight.SemiBold : FontWeight.Normal;
        }
        UpdateButtons();
        UpdateThemeLabel();
        DrawPreview();
    }

    private void UpdateThemeLabel()
    {
        if (_doc == null || ThemeBox.SelectedItem is not ComboBoxItem item) return;
        var current = ThemeWriter.CurrentTheme(_install!);
        var label = ThemeLabel(_doc.FileName, _doc.Kind == ThemeKind.UiTheme ? current : ThemeWriter.SchemeFor(_install!, current));
        if (!Equals(item.Content, label)) item.Content = label;
    }

    private void DrawPreview()
    {
        if (_doc == null || _install == null) return;
        HideHotspot();
        try { PreviewHost.Child = Preview.Build(_doc, _scheme, _install.Product); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException)
        { PreviewHost.Child = new TextBlock { Text = "The preview couldn't be drawn: " + e.Message, Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap }; }
    }

    private bool InUse()
    {
        if (_doc == null || _install == null) return false;
        var current = ThemeWriter.CurrentTheme(_install);
        var inUse = _doc.Kind == ThemeKind.UiTheme ? current : ThemeWriter.SchemeFor(_install, current);
        return string.Equals(inUse, _doc.FileName, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateButtons()
    {
        var doc = _doc;
        NewButton.IsEnabled = _install != null;
        RevertButton.IsEnabled = doc?.Changed == true;
        var saveDefault = _defaultsFolder != null && doc != null && DefaultThemes.IsDefault(doc);
        var own = doc?.IsYours == true;
        SaveButton.IsVisible = !saveDefault;
        SaveMenuButton.IsVisible = saveDefault;
        SaveButton.Content = own ? "Save" : "Save as…";
        SaveButton.IsEnabled = own ? doc is { Changed: true } : doc != null;
        ToolTip.SetTip(SaveButton, own
            ? "Save your changes into this theme (Ctrl+S)"
            : "Built-in and installed themes aren't changed in place; Save as makes your own copy.");
        if (saveDefault)
        {
            ToolTip.SetTip(SaveMenuButton, "Save as makes your own copy; Save default writes your changes into the repository's themes folder.");
            SaveDefaultItem.IsEnabled = doc!.Changed;
            ToolTip.SetTip(SaveDefaultItem, doc.Changed
                ? $"Write your changes into themes/{doc.DisplayName}.json"
                : "Change something first.");
        }
        var inUse = InUse();
        UseButton.IsEnabled = doc is { Changed: false } && !inUse;
        ToolTip.SetTip(UseButton, doc?.Changed == true ? "Save first; the program uses what's saved."
            : inUse ? $"{_install?.Name} is already using it."
            : doc?.Kind == ThemeKind.ColorScheme && _install?.Product == SublimeProduct.Merge
                ? "Switch Sublime Merge to this color scheme, for the theme it's using."
                : $"Switch {_install?.Name} to it.");
    }

    private void Revert_Click(object? sender, RoutedEventArgs e)
    {
        if (_doc == null) return;
        foreach (var entry in _doc.Entries) entry.Expression = entry.Original;
        BuildRows();
    }

    private void SaveButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_doc is { IsYours: true }) Save_Click(sender, e);
        else SaveAs_Click(sender, e);
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (_doc is not { IsYours: true, Changed: true } doc) return;
        try
        {
            var path = ThemeWriter.Save(doc);
            _open.Remove(OpenKey(doc.FileName));
            Log($"Saved into {path}.{(InUse() ? $" {_install!.Name} picks it up straight away." : "")}");
            FillThemes(doc.FileName);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException)
        { Log("Couldn't save: " + error.Message); }
    }

    // Developer-only: writes this default theme's edits back into its JSON file in the repository.
    private void SaveDefault_Click(object? sender, RoutedEventArgs e)
    {
        if (_doc is not { Changed: true } doc || _install == null || _defaultsFolder == null || !DefaultThemes.IsDefault(doc)) return;
        try
        {
            var path = DefaultThemes.Save(doc, _defaultsFolder);
            ApplyDefaults();
            _open.Remove(OpenKey(doc.FileName));
            Log($"Saved {Path.GetFileName(path)}.{(InUse() ? $" {_install.Name} picks it up straight away." : "")}");
            FillThemes(doc.FileName);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException)
        { Log("Couldn't save the default theme: " + error.Message); }
    }

    private async void SaveAs_Click(object? sender, RoutedEventArgs e)
    {
        if (_doc is not { } doc || _install is not { } install) return;
        var kind = doc.Kind == ThemeKind.UiTheme ? "UI theme" : "color scheme";
        var suggestion = doc.DisplayName + " Custom";
        for (var n = 2; ThemeWriter.Problem(install, doc.Kind, suggestion) != null && n < 100; n++) suggestion = $"{doc.DisplayName} Custom {n}";
        var name = await PromptDialog.AskName(this, "Save as", $"A name for your {kind}. It's saved in {install.UserFolder}.",
            suggestion, n => ThemeWriter.Problem(install, doc.Kind, n));
        if (name == null) return;
        try
        {
            var file = ThemeWriter.SaveAs(doc, name);
            // The edits now live in the new one; the original goes back to how it was.
            _open.Remove(OpenKey(doc.FileName));
            Log($"Saved {name}. Use it to switch {install.Name} to it.");
            FillThemes(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException)
        { Log("Couldn't save: " + error.Message); }
    }

    private async void New_Click(object? sender, RoutedEventArgs e)
    {
        if (_install is not { } install) return;
        IReadOnlyList<DefaultTheme> themes;
        try { themes = DefaultThemes.Load(_defaultsFolder); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            Log("Couldn't read the palettes: " + error.Message);
            return;
        }
        var choice = await PaletteDialog.Ask(this, install, themes);
        if (choice == null) return;
        // Replacing one this app made: unsaved edits to it would be lost, and an open copy would be stale.
        var files = new[] { choice.Name + ".sublime-theme", choice.Name + ".sublime-color-scheme" };
        if (files.Any(f => _open.TryGetValue(OpenKey(f), out var doc) && doc.Changed))
        {
            Log($"Save or revert your changes to {choice.Name} first.");
            return;
        }
        foreach (var file in files) _open.Remove(OpenKey(file));
        try
        {
            var made = DefaultThemes.Create(install, choice.Theme, choice.Name);
            if (choice.Use) DefaultThemes.Use(install, made);
            Log(choice.Use ? $"Made {choice.Name} and switched {install.Name} to it." : $"Made {choice.Name}. Use it to switch {install.Name} to it.");
            if (choice.Replacing) Log($"Replaced the {choice.Name} made before; the old files are kept as .bak.");
            FillThemes(Kind == ThemeKind.UiTheme ? made.Theme : made.Scheme);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException)
        { Log("Couldn't make it: " + error.Message); }
    }

    private void Use_Click(object? sender, RoutedEventArgs e)
    {
        if (_doc is not { Changed: false } doc) return;
        try
        {
            ThemeWriter.Use(doc);
            Log($"{_install!.Name} now uses {doc.DisplayName}.");
            FillThemes(doc.FileName);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException)
        { Log("Couldn't switch: " + error.Message); }
    }

    // F5: reads the program's files again, keeping unsaved edits.
    private void Reload()
    {
        foreach (var install in _installs.Values) install?.Refresh();
        ApplyDefaults();
        foreach (var key in _open.Where(o => !o.Value.Changed).Select(o => o.Key).ToList()) _open.Remove(key);
        FillThemes(_doc?.FileName);
        Log("Read the themes again.");
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        var unsaved = _open.Values.Where(d => d.Changed).Select(d => d.DisplayName).ToList();
        if (_quitting || unsaved.Count == 0)
        {
            SaveWindowBounds();
            return;
        }
        e.Cancel = true;
        if (await PromptDialog.Confirm(this, "Unsaved changes", $"Throw away your changes to {string.Join(", ", unsaved)}?", "Throw them away"))
        {
            _quitting = true;
            Close();
        }
    }

    // Back where it was last time, kept on a screen that's still there.
    private void RestoreWindowBounds()
    {
        if (_settings.WindowWidth is double savedWidth && double.IsFinite(savedWidth) && savedWidth > 0)
            Width = Math.Max(MinWidth, savedWidth);
        if (_settings.WindowHeight is double savedHeight && double.IsFinite(savedHeight) && savedHeight > 0)
            Height = Math.Max(MinHeight, savedHeight);
        var hasPosition = _settings.WindowX.HasValue && _settings.WindowY.HasValue;
        var position = hasPosition ? new PixelPoint(_settings.WindowX!.Value, _settings.WindowY!.Value) : Position;
        var screen = Screens.ScreenFromPoint(position) ?? Screens.Primary;
        if (screen != null)
        {
            var area = screen.WorkingArea;
            Width = Math.Clamp(Width, MinWidth, Math.Max(MinWidth, area.Width / screen.Scaling));
            Height = Math.Clamp(Height, MinHeight, Math.Max(MinHeight, area.Height / screen.Scaling));
            var width = (int)Math.Ceiling(Width * screen.Scaling);
            var height = (int)Math.Ceiling(Height * screen.Scaling);
            position = new PixelPoint(
                Math.Clamp(position.X, area.X, Math.Max(area.X, area.Right - width)),
                Math.Clamp(position.Y, area.Y, Math.Max(area.Y, area.Bottom - height)));
        }
        if (hasPosition)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = position;
        }
        _normalPosition = hasPosition ? position : null;
        _normalSize = new Size(Width, Height);
        if (_settings.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private void SaveWindowBounds()
    {
        var position = WindowState == WindowState.Normal ? Position : _normalPosition;
        if (position is not PixelPoint point) return;
        var size = WindowState == WindowState.Normal ? ClientSize : _normalSize;
        Save(_settings with
        {
            WindowX = point.X, WindowY = point.Y,
            WindowWidth = size.Width, WindowHeight = size.Height,
            WindowMaximized = WindowState == WindowState.Maximized
        });
    }

    // For the updater: closes without asking. Unsaved edits would be lost, so it only runs when nothing's unsaved.
    private void Quit()
    {
        _quitting = true;
        _appUpdateTimer.Stop();
        Close();
    }

    private void Log(string text) => StatusText.Text = text;

    private const string PreviewTip = "Click anything here to find the color behind it";

    // Clicking the preview finds the entry behind what was clicked: the preview tags each piece with where its color comes from.
    private void FindFromPreview(PointerPressedEventArgs e)
    {
        if (_doc == null || !e.GetCurrentPoint(PreviewHost).Properties.IsLeftButtonPressed || Hotspot(e) is not { } spot) return;
        if (EntryFor(spot.Source, out var why) is { } entry) GoTo(entry);
        else if (why.Length > 0) Log(why);
    }

    // Outlines what's under the mouse and says what it is, so it's clear what a click will find.
    private void ShowHotspot(PointerEventArgs e)
    {
        if (_doc == null || Hotspot(e) is not { } spot)
        {
            HideHotspot();
            return;
        }
        var entry = EntryFor(spot.Source, out var why);
        string tip;
        if (entry == null) tip = why;
        else
        {
            var name = entry.Section == Section.Rules ? $"{entry.Label} · {entry.Key}" : entry.Key;
            tip = $"{name}\n{VariableNotes.Describe(_doc.Kind, entry.Section, entry.Key)}\n" +
                  (entry.Unset ? "Not in this theme yet. Click to add it." : "Click to edit it.");
        }
        if (tip.Length == 0)
        {
            HideHotspot();
            return;
        }
        Canvas.SetLeft(HoverBox, spot.Area.X - 2);
        Canvas.SetTop(HoverBox, spot.Area.Y - 2);
        HoverBox.Width = spot.Area.Width + 4;
        HoverBox.Height = spot.Area.Height + 4;
        HoverBox.IsVisible = true;
        PreviewHost.Cursor = new Cursor(StandardCursorType.Hand);
        if (ToolTip.GetTip(PreviewHost) as string != tip) ToolTip.SetTip(PreviewHost, tip);
    }

    private void HideHotspot()
    {
        HoverBox.IsVisible = false;
        PreviewHost.Cursor = Cursor.Default;
        if (ToolTip.GetTip(PreviewHost) as string != PreviewTip) ToolTip.SetTip(PreviewHost, PreviewTip);
    }

    // The tagged piece of the preview under the pointer, and where it is on the hover layer.
    private (string Source, Rect Area)? Hotspot(PointerEventArgs e)
    {
        for (var v = e.Source as Visual; v != null && v != PreviewHost; v = v.GetVisualParent())
        {
            if (v is TextBlock { Inlines.Count: > 0 } block && RunAt(block, e.GetPosition(block)) is { } run)
            {
                var rects = block.TextLayout.HitTestTextRange(run.Start, run.Length).ToList();
                if (rects.Count > 0 && block.TranslatePoint(new Point(0, 0), HoverLayer) is { } at)
                {
                    var area = rects.Aggregate((a, b) => a.Union(b));
                    return (run.Source, area.Translate(new Vector(at.X, at.Y)));
                }
            }
            if (v is Control { Tag: string tag } control && tag.Split(' ')[0] is "var" or "global" or "rule" &&
                control.TranslatePoint(new Point(0, 0), HoverLayer) is { } corner)
                return (tag, new Rect(corner, control.Bounds.Size));
        }
        return null;
    }

    // The entry a tagged piece comes from, or why there isn't one to go to.
    private Entry? EntryFor(string source, out string why)
    {
        why = "";
        var parts = source.Split(' ');
        Entry? entry = null;
        if (parts[0] == "var")
        {
            if (_doc!.Kind != ThemeKind.UiTheme) return null;
            entry = parts.Skip(1).Select(n => _doc.Entries.FirstOrDefault(x => x.Section == Section.Variables && x.Key == n)).FirstOrDefault(x => x != null);
            if (entry == null) why = $"This theme doesn't set {parts[1]}, so the preview shows a stand-in color there.";
            return entry;
        }
        if (_doc!.Kind != ThemeKind.ColorScheme)
        {
            why = "That color comes from the color scheme. Pick Code themes to change it.";
            return null;
        }
        if (parts[0] == "global")
            entry = _doc.Entries.FirstOrDefault(x => x.Section == Section.Globals && x.Key == parts[1]);
        else if (int.TryParse(parts[1], out var rule))
        {
            var key = parts.Length > 2 ? parts[2] : "foreground";
            entry = _doc.Entries.FirstOrDefault(x => x.Section == Section.Rules && x.Rule == rule && x.Key == key);
        }
        if (entry == null) why = $"This scheme doesn't set {parts[^1]}, so the preview shows a stand-in color there.";
        return entry;
    }

    // The tagged run of code under the pointer, and where it sits in the line's text.
    private static (string Source, int Start, int Length)? RunAt(TextBlock block, Point point)
    {
        var at = block.TextLayout.HitTestPoint(point).TextPosition;
        var start = 0;
        foreach (var inline in block.Inlines!)
        {
            var length = inline is Run run ? run.Text?.Length ?? 0 : 1;
            if (at < start + length)
                return inline.GetValue(Preview.RunSourceProperty) is { } source ? (source, start, length) : null;
            start += length;
        }
        return null;
    }

    private void GoTo(Entry entry)
    {
        if (!_rows.Any(r => r.Entry == entry))
        {
            // Hidden by the filter or a checkbox: show everything.
            FilterBox.Text = "";
            ChangedOnly.IsChecked = false;
            OwnOnly.IsChecked = false;
        }
        // After the list has been rebuilt and laid out.
        Dispatcher.UIThread.Post(() =>
        {
            var row = _rows.FirstOrDefault(r => r.Entry == entry);
            if (row == null) return;
            var line = (Grid)row.Box.Parent!;
            // Put it in the middle of the list rather than at an edge.
            var top = line.TranslatePoint(new Point(0, 0), RowsPanel)?.Y ?? 0;
            RowsScroll.Offset = new Vector(RowsScroll.Offset.X, Math.Max(0, top - (RowsScroll.Viewport.Height - line.Bounds.Height) / 2));
            row.Box.Focus();
            line.Background = new SolidColorBrush(Color.FromArgb(70, 80, 150, 255));
            DispatcherTimer.RunOnce(() => line.Background = null, TimeSpan.FromMilliseconds(1200));
        }, DispatcherPriority.Loaded);
        var name = entry.Section == Section.Rules ? $"{entry.Label} · {entry.Key}" : entry.Key;
        Log($"{name}: {VariableNotes.Describe(_doc!.Kind, entry.Section, entry.Key)}");
    }

    private void Save(CommentarySettings settings)
    {
        _settings = settings;
        try { _settings.Save(SettingsPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log("Couldn't save settings: " + e.Message); }
    }

    private async void Settings_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new SettingsDialog(_settings, AppVersion, CheckNow);
        dialog.Opened += (_, _) => AppThemes.ApplyTitleBar(dialog, _themes.Resolve(_settings));
        if (await dialog.ShowDialog<SettingsDialog.Result?>(this) is not { } result) return;
        var moved = result.MergeFolder != _settings.MergeFolder || result.TextFolder != _settings.TextFolder;
        // Another folder means other files, so unsaved edits can't come along.
        var unsaved = _open.Values.Where(d => d.Changed).Select(d => d.DisplayName).ToList();
        if (moved && unsaved.Count > 0 && !await PromptDialog.Confirm(this, "Unsaved changes",
                $"Changing folders throws away your changes to {string.Join(", ", unsaved)}.", "Throw them away"))
        {
            Save(_settings with { AutoUpdateApp = result.AutoUpdate });
            return;
        }
        Save(_settings with { MergeFolder = result.MergeFolder, TextFolder = result.TextFolder, AutoUpdateApp = result.AutoUpdate });
        if (!moved) return;
        _open.Clear();
        FindInstalls();
    }

    private void Theme_Click(object? sender, RoutedEventArgs e)
    {
        var active = _themes.Resolve(_settings);
        var menu = new MenuFlyout { Placement = PlacementMode.Top };
        // Disabled so it can't be picked, but in the theme's text color rather than the dim disabled one.
        var heading = new TextBlock { Text = "APPEARANCE" };
        heading.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("AppTextBrush"));
        menu.Items.Add(new MenuItem { Header = heading, IsEnabled = false });
        foreach (var theme in _themes.Themes.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*,24"), Width = 230 };
            row.Children.Add(new TextBlock { Text = theme.Name == active.Name ? "●" : "○", Foreground = new SolidColorBrush(Color.Parse(theme.Accent)) });
            var label = new TextBlock { Text = theme.Name };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            var swatch = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.Parse(theme.Swatch ?? theme.Accent)) };
            swatch.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("AppLineBrush"));
            Grid.SetColumn(swatch, 2);
            row.Children.Add(swatch);
            var item = new MenuItem { Header = row };
            item.Click += (_, _) =>
            {
                Save(_settings with { ColorTheme = theme.Name, DarkTheme = theme.Dark });
                ApplyTheme();
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var edit = new MenuItem { Header = "Edit themes…" };
        edit.Click += async (_, _) =>
        {
            ThemeEditorDialog dialog;
            try { dialog = new ThemeEditorDialog(_themes, _themes.Resolve(_settings).Name); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log("Could not open the themes file: " + error.Message);
                return;
            }
            dialog.Opened += (_, _) => AppThemes.ApplyTitleBar(dialog, _themes.Resolve(_settings));
            if (await dialog.ShowDialog<bool>(this))
            {
                ApplyTheme();
                Log("Themes saved.");
            }
        };
        menu.Items.Add(edit);
        var open = new MenuItem { Header = "Open themes file" };
        open.Click += (_, _) =>
        {
            try
            {
                _themes.EnsureFile();
                Process.Start(new ProcessStartInfo(_themes.FilePath) { UseShellExecute = true });
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            { Log("Couldn't open the themes file: " + error.Message); }
        };
        menu.Items.Add(open);
        var reload = new MenuItem { Header = "Reload themes" };
        reload.Click += (_, _) =>
        {
            try
            {
                _themes.Reload(_settings.ColorTheme);
                ApplyTheme();
                Log("Themes reloaded.");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            { Log("Couldn't reload themes: " + error.Message); }
        };
        menu.Items.Add(reload);
        AppearanceButton.Flyout = menu;
        menu.ShowAt(AppearanceButton);
    }

    private void ApplyTheme()
    {
        var theme = _themes.Resolve(_settings);
        AppThemes.Apply(theme);
        AppThemes.ApplyTitleBar(this, theme);
    }
}
