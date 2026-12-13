using System.IO.Compression;
using Microsoft.Win32;

namespace ColorCommentary.Core;

public enum SublimeProduct { Merge, Text }

// Load order: built-in packages, then installed and loose ones, then User.
public enum Origin { BuiltIn, Installed, Package, User }

// One file inside a package: from a .sublime-package zip, or a loose file in Packages.
public sealed record Resource(string Package, string Path, Origin Origin, string Source, bool InZip)
{
    public string Name => System.IO.Path.GetFileName(Path);

    // The Packages/Package/Path form Sublime uses in settings.
    public string FullPath => $"Packages/{Package}/{Path}";

    public string ReadText()
    {
        if (!InZip) return File.ReadAllText(Source);
        using var zip = ZipFile.OpenRead(Source);
        var entry = zip.GetEntry(Path) ?? zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/') == Path)
            ?? throw new FileNotFoundException($"{Path} is missing from {System.IO.Path.GetFileName(Source)}.");
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }
}

// Where one of the two programs lives, and every theme-related file it can see.
public sealed class SublimeInstall
{
    // Only these are read; everything else in a package is left alone.
    private static readonly string[] Extensions =
        [".sublime-theme", ".hidden-theme", ".sublime-color-scheme", ".hidden-color-scheme", ".sublime-settings"];

    public SublimeProduct Product { get; }
    public string ProgramFolder { get; }
    public string DataFolder { get; }
    public string Name => Product == SublimeProduct.Merge ? "Sublime Merge" : "Sublime Text";
    public string PackagesFolder => Path.Combine(DataFolder, "Packages");
    public string UserFolder => Path.Combine(PackagesFolder, "User");
    public bool Portable { get; }

    private IReadOnlyList<Resource>? _resources;

    public SublimeInstall(SublimeProduct product, string programFolder, string? dataFolder = null)
    {
        Product = product;
        ProgramFolder = Path.GetFullPath(programFolder);
        // A Data folder beside the program means a portable copy, which keeps everything there.
        var portable = Path.Combine(ProgramFolder, "Data");
        Portable = dataFolder == null && Directory.Exists(portable);
        DataFolder = dataFolder ?? (Portable ? portable
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Name));
    }

    public static string ExeName(SublimeProduct product) => product == SublimeProduct.Merge ? "sublime_merge.exe" : "sublime_text.exe";

    // The folder holding the program: the override if there is one, else the usual places and the uninstall entry.
    public static SublimeInstall? Find(SublimeProduct product, string? folder = null)
    {
        var exe = ExeName(product);
        if (!string.IsNullOrWhiteSpace(folder))
            return File.Exists(Path.Combine(folder, exe)) ? new SublimeInstall(product, folder) : null;
        var name = product == SublimeProduct.Merge ? "Sublime Merge" : "Sublime Text";
        var candidates = new List<string>();
        foreach (var root in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            candidates.Add(Path.Combine(Environment.GetFolderPath(root), name));
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", name));
        if (OperatingSystem.IsWindows()) candidates.InsertRange(0, UninstallLocations(name));
        var found = candidates.FirstOrDefault(c => !string.IsNullOrEmpty(c) && File.Exists(Path.Combine(c, exe)));
        return found == null ? null : new SublimeInstall(product, found);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static IEnumerable<string> UninstallLocations(string name)
    {
        var places = new (RegistryKey Root, string Key)[]
        {
            (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
        };
        var found = new List<string>();
        foreach (var (root, path) in places)
        {
            try
            {
                using var key = root.OpenSubKey(path);
                if (key == null) continue;
                foreach (var sub in key.GetSubKeyNames())
                {
                    using var app = key.OpenSubKey(sub);
                    if (app?.GetValue("DisplayName") is string display && display.StartsWith(name, StringComparison.OrdinalIgnoreCase) &&
                        app.GetValue("InstallLocation") is string location && location.Length > 0)
                        found.Add(location.TrimEnd('\\'));
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        return found;
    }

    public IReadOnlyList<Resource> Resources => _resources ??= Load();

    // Read again on the next use, after something was saved.
    public void Refresh() => _resources = null;

    // Every resource with this file name, in load order, so later ones override earlier ones.
    public IReadOnlyList<Resource> Named(string fileName) =>
        Resources.Where(r => string.Equals(r.Name, Path.GetFileName(fileName.Replace('\\', '/')), StringComparison.OrdinalIgnoreCase)).ToList();

    private List<Resource> Load()
    {
        // Keyed by package and path: a loose file overrides the same file in the package's zip.
        var found = new Dictionary<(string, string), Resource>(new PathComparer());
        void Zips(string folder, Origin origin)
        {
            if (!Directory.Exists(folder)) return;
            string[] files;
            try { files = Directory.GetFiles(folder, "*.sublime-package"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
            foreach (var file in files)
            {
                var package = Path.GetFileNameWithoutExtension(file);
                try
                {
                    using var zip = ZipFile.OpenRead(file);
                    foreach (var entry in zip.Entries)
                    {
                        var path = entry.FullName.Replace('\\', '/');
                        if (Wanted(path)) found[(package, path)] = new Resource(package, path, origin, file, true);
                    }
                }
                catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { }
            }
        }
        Zips(Path.Combine(ProgramFolder, "Packages"), Origin.BuiltIn);
        Zips(Path.Combine(DataFolder, "Installed Packages"), Origin.Installed);
        string[] folders = [];
        try { if (Directory.Exists(PackagesFolder)) folders = Directory.GetDirectories(PackagesFolder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        foreach (var folder in folders)
        {
            var package = Path.GetFileName(folder);
            var origin = package.Equals("User", StringComparison.OrdinalIgnoreCase) ? Origin.User : Origin.Package;
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    var path = Path.GetRelativePath(folder, file).Replace('\\', '/');
                    if (Wanted(path)) found[(package, path)] = new Resource(package, path, origin, file, false);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        // Default first, User last, every other package by name, built-in or not.
        return found.Values
            .OrderBy(r => r.Package.Equals("Default", StringComparison.OrdinalIgnoreCase) ? 0
                : r.Package.Equals("User", StringComparison.OrdinalIgnoreCase) ? 2 : 1)
            .ThenBy(r => r.Package, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool Wanted(string path) =>
        Extensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    private sealed class PathComparer : IEqualityComparer<(string, string)>
    {
        public bool Equals((string, string) x, (string, string) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.Item1, y.Item1) && StringComparer.OrdinalIgnoreCase.Equals(x.Item2, y.Item2);

        public int GetHashCode((string, string) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Item1), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Item2));
    }
}
