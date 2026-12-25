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

    [Fact]
    public void QuotedDriveRoot_OnWindows_ResolvesToTheDriveRoot()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var drive = Root[0];

        // On Windows, "C:\" arrives as C:". Without the root separator, C: alone is drive-relative.
        Assert.Equal(
            Path.GetFullPath($@"{drive}:\"),
            StartupArguments.ReadFolder([$"{drive}:\""], CurrentDirectory));
    }

    [Theory]
    [InlineData("re<po")]
    [InlineData("re>po")]
    [InlineData("re?po")]
    [InlineData("re*po")]
    [InlineData("re|po")]
    [InlineData("re:po")]
    public void InvalidWindowsCharacters_OnWindows_ReturnNull(string argument)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Null(StartupArguments.ReadFolder([argument], CurrentDirectory));
    }

    [Fact]
    public void DoubleTrailingQuote_OnWindows_ReturnsNull()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Only one trailing quote is removed. A second one stays and is not valid path text.
        Assert.Null(StartupArguments.ReadFolder(["repo\"\""], CurrentDirectory));
    }

    [Fact]
    public void UnquotedDriveLetter_OnWindows_ResolvesFromTheCurrentDirectory()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var drive = Root[0];

        // Only a removed quote turns C: into the drive root. Without a quote it stays drive-relative.
        var expected = Path.GetFullPath(CurrentDirectory);
        Assert.Equal(expected, StartupArguments.ReadFolder([$"{drive}:"], CurrentDirectory));
        Assert.Equal(expected, StartupArguments.ReadFolder([$"{char.ToLowerInvariant(drive)}:"], CurrentDirectory));
    }

    [Fact]
    public void ExtendedLengthDrivePath_OnWindows_IsKept()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var repository = $@"\\?\{Root}repo";

        Assert.Equal(
            Path.GetFullPath(repository),
            StartupArguments.ReadFolder([repository], CurrentDirectory));
        Assert.Equal(
            Path.GetFullPath($@"\\.\{Root}repo"),
            StartupArguments.ReadFolder([$@"\\.\{Root}repo"], CurrentDirectory));
    }

    [Fact]
    public void QuotedExtendedLengthDriveRoot_OnWindows_ResolvesToTheDriveRoot()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var drive = Root[0];

        // On Windows, "\\?\C:\" arrives as \\?\C:". Only the removed quote makes it the drive root.
        Assert.Equal(
            Path.GetFullPath($@"\\?\{drive}:\"),
            StartupArguments.ReadFolder([$@"\\?\{drive}:" + '"'], CurrentDirectory));
    }

    [Fact]
    public void QuotedExtendedLengthLowercaseDriveRoot_OnWindows_ResolvesToTheDriveRoot()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var drive = char.ToLowerInvariant(Root[0]);

        // On Windows, "\\?\c:\" arrives as \\?\c:". Only the removed quote makes it the drive root.
        Assert.Equal(
            Path.GetFullPath($@"\\?\{drive}:\"),
            StartupArguments.ReadFolder([$@"\\?\{drive}:" + '"'], CurrentDirectory));
    }

    [Fact]
    public void QuotedDeviceDriveRoot_OnWindows_ResolvesToTheDriveRoot()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var drive = Root[0];

        // On Windows, "\\.\C:\" arrives as \\.\C:". Only the removed quote makes it the drive root.
        Assert.Equal(
            Path.GetFullPath($@"\\.\{drive}:\"),
            StartupArguments.ReadFolder([$@"\\.\{drive}:" + '"'], CurrentDirectory));
    }

    [Fact]
    public void UnquotedExtendedLengthDriveRoot_OnWindows_IsKept()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var drive = Root[0];

        // Without a removed quote, \\?\C: stays as-is (matching Path.GetFullPath). It is not a drive root.
        Assert.Equal(
            Path.GetFullPath($@"\\?\{drive}:"),
            StartupArguments.ReadFolder([$@"\\?\{drive}:"], CurrentDirectory));
    }

    [Fact]
    public void ExtendedLengthUncPath_OnWindows_IsKept()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var repository = @"\\?\UNC\server\share\repo";

        Assert.Equal(
            Path.GetFullPath(repository),
            StartupArguments.ReadFolder([repository], CurrentDirectory));
    }

    [Fact]
    public void QuotedExtendedLengthRepositoryPath_OnWindows_IsKept()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var repository = $@"\\?\{Root}repo";

        // On Windows, "\\?\C:\repo\" arrives as \\?\C:\repo". Removing the quote keeps the path unchanged.
        Assert.Equal(
            Path.GetFullPath(repository),
            StartupArguments.ReadFolder([repository + '"'], CurrentDirectory));
    }

    [Fact]
    public void QuotedExtendedLengthUncShareRoot_OnWindows_IsKept()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var share = @"\\?\UNC\server\share";

        // On Windows, "\\?\UNC\server\share\" arrives as \\?\UNC\server\share". Removing the quote keeps it unchanged.
        Assert.Equal(
            Path.GetFullPath(share),
            StartupArguments.ReadFolder([share + '"'], CurrentDirectory));
    }
}
