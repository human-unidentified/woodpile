using Woodpile.App;

namespace Woodpile.Tests.App;

public sealed class AskPassHelperTests
{
    [Fact]
    public void IsRequested_IsOnlyForAQuestion()
    {
        var folder = Path.GetTempPath();
        var file = typeof(AskPassHelperTests).Assembly.Location;

        Assert.True(AskPassHelper.IsRequested(["Password for 'https://example.invalid': "], "ask"));
        Assert.False(AskPassHelper.IsRequested(["Password: "], null));
        Assert.False(AskPassHelper.IsRequested([folder], "ask"));
        Assert.False(AskPassHelper.IsRequested([file], "ask"));
    }

    [Fact]
    public void IsRequested_ExistingFolderWithATrailingQuote_IsNotAQuestion()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // On Windows, "D:\my repo\" arrives as D:\my repo" and must not look like a question.
        var folder = Path.GetTempPath();

        Assert.False(AskPassHelper.IsRequested([folder + "\""], "ask"));
    }
}
