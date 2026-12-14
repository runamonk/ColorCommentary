using System.IO.Pipes;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Threading;

namespace ColorCommentary;

internal static class Program
{
    // Its own settings live here. --data points somewhere else, handy for a test run.
    public static string DataFolder { get; internal set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ColorCommentary");

    // Per user, so two people signed in to one computer each get their own copy.
    private static readonly string InstanceName = "ColorCommentary-" + Environment.UserName;

    [STAThread]
    public static void Main(string[] args)
    {
        var data = Array.IndexOf(args, "--data");
        if (data >= 0 && data + 1 < args.Length) DataFolder = Path.GetFullPath(args[data + 1]);
        // Two copies would each hold their own unsaved edits to the same files, so there is only ever one.
        using var running = new Mutex(false, InstanceName, out var first);
        if (!first)
        {
            ShowOpenCopy();
            return;
        }
        ListenForCopies();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static void ShowOpenCopy()
    {
        try
        {
            // Lets the open copy take the foreground; Windows only allows that with this process's say-so.
            AllowSetForegroundWindow(-1);
            using var pipe = new NamedPipeClientStream(".", InstanceName, PipeDirection.Out);
            // Connecting is the whole message.
            pipe.Connect(2000);
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { }
    }

    private static void ListenForCopies() => new Thread(() =>
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(InstanceName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                pipe.WaitForConnection();
                Dispatcher.UIThread.Post(App.ShowWindow);
            }
            catch (IOException) { return; }
        }
    }) { IsBackground = true }.Start();

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
