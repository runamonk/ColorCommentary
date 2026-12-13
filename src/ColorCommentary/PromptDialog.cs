using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace ColorCommentary;

// Small questions: a name for a new theme, or whether to throw away changes.
internal sealed class PromptDialog : Window
{
    private PromptDialog(string title)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    // Null when cancelled. Problem says what's wrong with a name, or null when it will do.
    public static Task<string?> AskName(Window owner, string title, string text, string suggestion, Func<string, string?> problem)
    {
        var dialog = new PromptDialog(title);
        var box = new TextBox { Text = suggestion };
        Avalonia.Automation.AutomationProperties.SetName(box, title);
        var error = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsVisible = false };
        error.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("AppErrorBrush"));
        var ok = new Button { Content = "Save", Classes = { "action", "primary" }, IsDefault = true };
        void Check()
        {
            var why = problem(box.Text ?? "");
            error.Text = why;
            error.IsVisible = why != null && (box.Text ?? "").Trim().Length > 0;
            ok.IsEnabled = why == null;
        }
        box.TextChanged += (_, _) => Check();
        ok.Click += (_, _) => { if (problem(box.Text ?? "") == null) dialog.Close((box.Text ?? "").Trim()); };
        dialog.Content = Layout(text, box, error, Buttons(dialog, ok));
        dialog.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
            Check();
        };
        return dialog.ShowDialog<string?>(owner);
    }

    public static async Task<bool> Confirm(Window owner, string title, string text, string yes)
    {
        var dialog = new PromptDialog(title);
        var ok = new Button { Content = yes, Classes = { "action", "primary" }, IsDefault = true };
        ok.Click += (_, _) => dialog.Close(true);
        dialog.Content = Layout(text, Buttons(dialog, ok));
        return await dialog.ShowDialog<bool>(owner);
    }

    private static StackPanel Buttons(Window dialog, Button ok)
    {
        var cancel = new Button { Content = "Cancel", Classes = { "action", "quiet" }, IsCancel = true };
        cancel.Click += (_, _) => dialog.Close();
        return new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            Margin = new Thickness(0, 6, 0, 0), Children = { cancel, ok } };
    }

    private static StackPanel Layout(string text, params Control[] rest)
    {
        var panel = new StackPanel { Margin = new Thickness(24), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        foreach (var control in rest) panel.Children.Add(control);
        return panel;
    }
}
