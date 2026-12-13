using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ColorCommentary.Core;

namespace ColorCommentary;

public partial class SettingsDialog : Window
{
    internal sealed record Result(string? MergeFolder, string? TextFolder, bool AutoUpdate);

    private readonly Func<Task>? _checkNow;

    // Avalonia's runtime XAML loader needs a public parameterless constructor.
    public SettingsDialog()
    {
        InitializeComponent();
    }

    internal SettingsDialog(CommentarySettings settings, string version, Func<Task> checkNow) : this()
    {
        _checkNow = checkNow;
        MergeFolder.Text = settings.MergeFolder;
        TextFolder.Text = settings.TextFolder;
        AutoUpdate.IsChecked = settings.AutoUpdateApp;
        VersionText.Text = $"Version {version}";
        MergeFolder.TextChanged += (_, _) => ShowFound(SublimeProduct.Merge, MergeFolder, MergeFound);
        TextFolder.TextChanged += (_, _) => ShowFound(SublimeProduct.Text, TextFolder, TextFound);
        ShowFound(SublimeProduct.Merge, MergeFolder, MergeFound);
        ShowFound(SublimeProduct.Text, TextFolder, TextFound);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private static void ShowFound(SublimeProduct product, TextBox folder, TextBlock found)
    {
        var install = SublimeInstall.Find(product, Clean(folder.Text));
        found.Text = install == null
            ? (Clean(folder.Text) == null ? "Not found." : $"There's no {SublimeInstall.ExeName(product)} in that folder.")
            : $"Using {install.ProgramFolder}{(install.Portable ? " (portable)" : "")}, with its packages in {install.PackagesFolder}.";
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim().Trim('"');

    private async Task Browse(TextBox box)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "The folder with the program in it" });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { } path) box.Text = path;
    }

    private async void BrowseMerge_Click(object? sender, RoutedEventArgs e) => await Browse(MergeFolder);

    private async void BrowseText_Click(object? sender, RoutedEventArgs e) => await Browse(TextFolder);

    private void Save_Click(object? sender, RoutedEventArgs e) =>
        Close(new Result(Clean(MergeFolder.Text), Clean(TextFolder.Text), AutoUpdate.IsChecked == true));

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    // The answer goes to the main window's status bar.
    private async void CheckNow_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button button) button.IsEnabled = false;
        try { if (_checkNow != null) await _checkNow(); }
        finally { if (sender is Button b) b.IsEnabled = true; }
    }
}
