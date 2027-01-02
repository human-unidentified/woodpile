using Woodpile.App.ViewModels;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class GitErrorHintsTests
{
    private const string LongPathHint =
        "Windows limits a path to 260 characters. To allow longer paths in this repository, run: git config core.longpaths true";

    private const string LongPathError =
        "fatal: cannot create directory at 'very/long/path': Filename too long";

    [Fact]
    public void For_FilenameTooLong_ReturnsHintOnWindows()
    {
        Assert.Equal(LongPathHint, GitErrorHints.For(LongPathError, isWindows: true));
    }

    [Fact]
    public void For_UnableToCreateFile_ReturnsHintOnWindows()
    {
        var error = "error: unable to create file very/long/path/file.txt: Filename too long";

        Assert.Equal(LongPathHint, GitErrorHints.For(error, isWindows: true));
    }

    [Fact]
    public void For_MultiLineError_ReturnsHintOnWindows()
    {
        var error = "hint: some earlier line\n" + LongPathError + "\nwarning: another line";

        Assert.Equal(LongPathHint, GitErrorHints.For(error, isWindows: true));
    }

    [Fact]
    public void For_OtherError_ReturnsNoHint()
    {
        Assert.Null(GitErrorHints.For("fatal: not a git repository", isWindows: true));
    }

    [Fact]
    public void For_EmptyText_ReturnsNoHint()
    {
        Assert.Null(GitErrorHints.For(string.Empty, isWindows: true));
    }

    [Fact]
    public void For_FilenameTooLong_ReturnsNoHintOutsideWindows()
    {
        Assert.Null(GitErrorHints.For(LongPathError, isWindows: false));
    }

    [Fact]
    public void Format_GitExceptionWithFilenameTooLong_PutsGitTextFirstThenHintOnWindows()
    {
        var exception = new GitException(
            "git",
            ["checkout"],
            "repo",
            exitCode: 128,
            LongPathError);

        var expected = OperatingSystem.IsWindows()
            ? LongPathError + Environment.NewLine + Environment.NewLine + LongPathHint
            : LongPathError;

        Assert.Equal(expected, UiErrors.Format(exception));
    }

    [Fact]
    public void Format_NonGitException_GetsNoHint()
    {
        var exception = new InvalidOperationException(LongPathError);

        Assert.Equal(LongPathError, UiErrors.Format(exception));
    }

    // A headless window test cannot make the real remote read throw a fabricated
    // "Filename too long" GitException, so the call site is pinned in the source.
    // The hint text itself is covered by the Format tests above.
    [Fact]
    public void RemoteFailureDialog_UsesUiErrorsFormat()
    {
        var path = Path.Combine(
            RepositoryRoot.Locate(), "src", "Woodpile.App", "Views", "MainWindow", "MainWindow.Commands.cs");
        var line = File.ReadLines(path)
            .Single(text => text.Contains("\"Remote failed\"", StringComparison.Ordinal));

        Assert.Contains("UiErrors.Format(exception)", line);
    }
}
