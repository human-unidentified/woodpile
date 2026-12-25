using Woodpile.App;

namespace Woodpile.Tests.App;

public sealed class StartupArgumentsTests
{
    private static readonly string Root = Path.GetPathRoot(Path.GetTempPath())!;
    private static readonly string CurrentDirectory = Path.Combine(Root, "work");

    [Fact]
    public void FullPath_ReturnsTheFullPath()
    {
        var folder = Path.Combine(Root, "repos", "demo");

        Assert.Equal(
            Path.GetFullPath(folder),
            StartupArguments.ReadFolder([folder], CurrentDirectory));
    }

    [Fact]
    public void Dot_ReturnsTheCurrentDirectory()
    {
        Assert.Equal(
            Path.GetFullPath(CurrentDirectory),
            StartupArguments.ReadFolder(["."], CurrentDirectory));
    }

    [Fact]
    public void RelativePath_ResolvesFromTheCurrentDirectory()
    {
        var relative = Path.Combine("repos", "demo");

        Assert.Equal(
            Path.GetFullPath(Path.Combine(CurrentDirectory, relative)),
            StartupArguments.ReadFolder([relative], CurrentDirectory));
    }

    [Fact]
    public void PathWithSpaces_IsKept()
    {
        var folder = Path.Combine(Root, "my repos", "demo");

        Assert.Equal(
            Path.GetFullPath(folder),
            StartupArguments.ReadFolder([folder], CurrentDirectory));
    }

    [Fact]
    public void PathWithCyrillicLetters_IsKept()
    {
        var folder = Path.Combine(Root, "мои репозитории", "demo");

        Assert.Equal(
            Path.GetFullPath(folder),
            StartupArguments.ReadFolder([folder], CurrentDirectory));
    }

    [Fact]
    public void NoArguments_ReturnsNull() =>
        Assert.Null(StartupArguments.ReadFolder([], CurrentDirectory));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyText_ReturnsNull(string argument) =>
        Assert.Null(StartupArguments.ReadFolder([argument], CurrentDirectory));

    [Theory]
    [InlineData("--unknown")]
    [InlineData("--restarted")]
    [InlineData("--without-tabs")]
    public void OptionArgument_ReturnsNull(string argument) =>
        Assert.Null(StartupArguments.ReadFolder([argument], CurrentDirectory));

    [Fact]
    public void OnlyTheFirstArgumentIsRead()
    {
        var folder = Path.Combine(Root, "repos", "demo");

        Assert.Equal(
            Path.GetFullPath(folder),
            StartupArguments.ReadFolder([folder, "other"], CurrentDirectory));
        Assert.Null(StartupArguments.ReadFolder(["--unknown", folder], CurrentDirectory));
    }

    [Fact]
    public void InvalidPath_ReturnsNullInsteadOfThrowing() =>
        Assert.Null(StartupArguments.ReadFolder(["re\0po"], CurrentDirectory));

    [Fact]
    public void TrailingQuote_OnWindows_IsRemoved()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var folder = Path.Combine(Root, "my repo");

        // On Windows, "D:\my repo\" arrives as D:\my repo" (the backslash escapes the closing quote).
        Assert.Equal(
            Path.GetFullPath(folder),
            StartupArguments.ReadFolder([folder + "\""], CurrentDirectory));
    }
}
