using System.IO.Compression;
using ColorCommentary.Core;

namespace ColorCommentary.Tests;

// A pretend Sublime: a program folder with zipped built-ins, and a data folder of loose packages.
internal sealed class TestInstall : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "cc-test-" + Guid.NewGuid().ToString("N")[..8]);
    public string Program => Path.Combine(Root, "Program");
    // Portable, so the program finds this data folder by itself.
    public string Data => Path.Combine(Program, "Data");

    public TestInstall(SublimeProduct product = SublimeProduct.Merge)
    {
        Directory.CreateDirectory(Path.Combine(Program, "Packages"));
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Program, SublimeInstall.ExeName(product)), "");
        Install = new SublimeInstall(product, Program);
    }

    public SublimeInstall Install { get; }

    public void BuiltIn(string package, params (string Path, string Text)[] files)
    {
        using var zip = ZipFile.Open(Path.Combine(Program, "Packages", package + ".sublime-package"), ZipArchiveMode.Create);
        foreach (var (path, text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(path).Open());
            writer.Write(text);
        }
        Install.Refresh();
    }

    public string Loose(string package, string path, string text)
    {
        var file = Path.Combine(Data, "Packages", package, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        Install.Refresh();
        return file;
    }

    public string User(string name) => Path.Combine(Data, "Packages", "User", name);

    public void Dispose()
    {
        try { Directory.Delete(Root, true); }
        catch (IOException) { }
    }
}
