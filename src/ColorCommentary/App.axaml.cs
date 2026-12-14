using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace ColorCommentary;

public partial class App : Application
{
    internal static MainWindow? Window { get; private set; }

    // Another copy was started: bring this one to the front instead.
    internal static void ShowWindow()
    {
        if (Window == null) return;
        if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
        Window.Show();
        // Windows may refuse to hand over the foreground; going topmost for a moment still puts it on top.
        Window.Topmost = true;
        Window.Topmost = false;
        Window.Activate();
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Window = new MainWindow();
            desktop.MainWindow = Window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
