using ColorCommentary.Core;

namespace ColorCommentary.Tests;

public class InstallTests
{
    [Fact]
    public void FilesLoadDefaultFirstThenByPackageThenUser()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge.sublime-theme", "{}"), ("button.png", ""));
        t.BuiltIn("Default", ("Preferences.sublime-settings", "{}"));
        t.Loose("User", "Merge.sublime-theme", "{}");
        t.Loose("Dracula", "Dracula.sublime-theme", "{}");
        var order = t.Install.Resources.Select(r => $"{r.Package}/{r.Path}").ToList();
        Assert.Equal(["Default/Preferences.sublime-settings", "Dracula/Dracula.sublime-theme", "Theme - Merge/Merge.sublime-theme", "User/Merge.sublime-theme"], order);
        Assert.Equal([Origin.BuiltIn, Origin.User], t.Install.Named("Merge.sublime-theme").Select(r => r.Origin));
    }

    [Fact]
    public void ALooseFileReplacesTheSameFileInItsZip()
    {
        using var t = new TestInstall();
        t.BuiltIn("Theme - Merge", ("Merge.sublime-theme", "{\"zip\": 1}"));
        t.Loose("Theme - Merge", "Merge.sublime-theme", "{\"loose\": 1}");
        var only = Assert.Single(t.Install.Named("Merge.sublime-theme"));
        Assert.Contains("loose", only.ReadText());
    }

    [Fact]
    public void ADataFolderBesideTheProgramMeansPortable()
    {
        using var t = new TestInstall();
        Directory.CreateDirectory(Path.Combine(t.Program, "Data"));
        var install = SublimeInstall.Find(SublimeProduct.Merge, t.Program)!;
        Assert.True(install.Portable);
        Assert.Equal(Path.Combine(t.Program, "Data"), install.DataFolder);
        Assert.Null(SublimeInstall.Find(SublimeProduct.Text, t.Program));
    }
}
