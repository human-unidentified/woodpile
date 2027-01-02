using System.Text;
using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class ExecutableFileRuleTests
{
    [Theory]
    [InlineData("run.exe")]
    [InlineData("RUN.BAT")]
    [InlineData("setup.msi")]
    [InlineData("script.ps1")]
    [InlineData("deploy.sh")]
    [InlineData("shortcut.lnk")]
    [InlineData("app.py")]
    [InlineData("link.url")]
    [InlineData("clickonce.appref-ms")]
    [InlineData("site.website")]
    [InlineData("command.scf")]
    [InlineData("app.settingcontent-ms")]
    [InlineData("lib.library-ms")]
    [InlineData("search.search-ms")]
    [InlineData("launcher.application")]
    [InlineData("package.msix")]
    [InlineData("bundle.msixbundle")]
    [InlineData("package.appx")]
    [InlineData("bundle.appxbundle")]
    [InlineData("installer.appinstaller")]
    [InlineData("module.pyc")]
    [InlineData("archive.pyz")]
    [InlineData("windowed.pyzw")]
    public void DangerousExtensions_NeedConfirmation(string name)
    {
        Assert.True(ExecutableFileRule.IsPotentiallyExecutable(name, ReadOnlySpan<byte>.Empty));
    }

    [Theory]
    [InlineData("mystery.abc")]
    [InlineData("file.unknown")]
    [InlineData("data.xyz")]
    public void UnknownExtensions_DefaultToConfirmation(string name)
    {
        Assert.True(ExecutableFileRule.IsPotentiallyExecutable(name, ReadOnlySpan<byte>.Empty));
        Assert.False(ExecutableFileRule.IsSafeExtension(name));
    }

    [Theory]
    [InlineData("README")]
    [InlineData("LICENSE")]
    [InlineData("Makefile")]
    [InlineData("no-extension")]
    public void ExtensionlessFiles_DefaultToConfirmation(string name)
    {
        Assert.True(ExecutableFileRule.IsPotentiallyExecutable(name, ReadOnlySpan<byte>.Empty));
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("README.md")]
    [InlineData("Program.cs")]
    [InlineData("config.json")]
    [InlineData("pages.html")]
    [InlineData("style.css")]
    [InlineData("photo.PNG")]
    [InlineData("manual.pdf")]
    [InlineData("clip.mp4")]
    [InlineData("track.mp3")]
    [InlineData("table.csv")]
    [InlineData("data.bin")]
    [InlineData("archive.zip")]
    [InlineData("model.psd")]
    [InlineData("trusted.meta")]
    public void SafeExtensions_NeedNoConfirmation(string name)
    {
        Assert.False(ExecutableFileRule.IsPotentiallyExecutable(name, ReadOnlySpan<byte>.Empty));
        Assert.True(ExecutableFileRule.IsSafeExtension(name));
    }

    [Theory]
    [InlineData("100755", true)]
    [InlineData("100644", false)]
    [InlineData(null, false)]
    public void GitExecutableMode_NeedsConfirmation(string? mode, bool executable)
    {
        Assert.Equal(executable, ExecutableFileRule.IsExecutableMode(mode));
    }

    [Fact]
    public void InspectionErrors_AreTreatedAsPotentiallyExecutable()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-exec-").FullName;
        try
        {
            var missing = Path.Combine(folder, "missing.txt");
            var directory = Path.Combine(folder, "dir.txt");
            Directory.CreateDirectory(directory);

            Assert.True(ExecutableFileRule.IsPotentiallyExecutable(missing));
            Assert.True(ExecutableFileRule.IsPotentiallyExecutable(directory));
            Assert.True(ExecutableFileRule.IsPotentiallyExecutable(string.Empty));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("Program.cs")]
    [InlineData("README.md")]
    [InlineData("image.png")]
    public void OrdinaryFiles_NeedNoConfirmation(string name)
    {
        Assert.False(ExecutableFileRule.IsPotentiallyExecutable(name, ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void Shebang_NeedsConfirmationEvenForATextExtension()
    {
        Assert.True(ExecutableFileRule.IsPotentiallyExecutable("tool.txt", "#!"u8));
        Assert.False(ExecutableFileRule.IsPotentiallyExecutable("tool.txt", "#"u8));
        Assert.False(ExecutableFileRule.IsPotentiallyExecutable("tool.txt", ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void Inspect_FileReadsExtensionShebangAndUnixMode()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-exec-").FullName;
        try
        {
            var script = Path.Combine(folder, "run.sh");
            File.WriteAllText(script, "echo hi");
            var text = Path.Combine(folder, "notes.txt");
            File.WriteAllText(text, "hello");
            var shebang = Path.Combine(folder, "tool.txt");
            File.WriteAllBytes(shebang, Encoding.UTF8.GetBytes("#!/bin/sh\necho hi\n"));
            var mystery = Path.Combine(folder, "mystery.foo");
            File.WriteAllText(mystery, "plain text");
            var extensionless = Path.Combine(folder, "README");
            File.WriteAllText(extensionless, "readme");

            Assert.True(ExecutableFileRule.IsPotentiallyExecutable(script));
            Assert.False(ExecutableFileRule.IsPotentiallyExecutable(text));
            Assert.True(ExecutableFileRule.IsPotentiallyExecutable(shebang));
            Assert.True(ExecutableFileRule.IsPotentiallyExecutable(mystery));
            Assert.True(ExecutableFileRule.IsPotentiallyExecutable(extensionless));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
