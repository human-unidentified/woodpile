using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class GitCheckTimeoutTests
{
    [Theory]
    [InlineData(@"C:\git\git.exe", @"C:\git\git.exe")]
    [InlineData("  C:\\git\\git.exe ", @"C:\git\git.exe")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void ErrorFor_savedPath_isNull(string? checkedPath, string accepted)
    {
        Assert.Null(GitCheckTimeout.ErrorFor(checkedPath, accepted, 10));
    }

    [Fact]
    public void ErrorFor_changedPath_returnsError()
    {
        var error = GitCheckTimeout.ErrorFor(@"C:\other\git.exe", @"C:\git\git.exe", 10);

        Assert.Equal("Git did not answer in 10 seconds. Check the git path.", error);
    }

    [Fact]
    public void ErrorFor_savedPath_replacesAnEarlierError()
    {
        var error = "File not found: x";

        error = GitCheckTimeout.ErrorFor("git", "git", 10);

        Assert.Null(error);
    }
}
