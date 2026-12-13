using Avalonia;

namespace ColorCommentary;

internal static class Program
{
    // Its own settings live here. --data points somewhere else, handy for a test run.
    public static string DataFolder { get; internal set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ColorCommentary");

    [STAThread]
    public static void Main(string[] args)
    {
        var data = Array.IndexOf(args, "--data");
        if (data >= 0 && data + 1 < args.Length) DataFolder = Path.GetFullPath(args[data + 1]);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
