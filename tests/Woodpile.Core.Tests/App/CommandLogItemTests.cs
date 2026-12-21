using Woodpile.App.ViewModels;
using Woodpile.Core.Git;
using Woodpile.Core.Infra;

namespace Woodpile.Core.Tests.App;

public sealed class CommandLogItemTests
{
    private static CommandLogItem Create(int? exitCode = 0, string? error = null, params string[] arguments) =>
        CommandLogItem.FromEntry(new CommandLogEntry(
            "git",
            arguments,
            @"C:\repo",
            TimeSpan.FromMilliseconds(42),
            exitCode,
            error,
            "demo"));

    [Fact]
    public void CopyText_IsGitWithQuotedArguments()
    {
        var item = Create(0, null, "commit", "-m", "two words");

        Assert.Equal("git commit -m \"two words\"", item.CopyText);
    }

    [Fact]
    public void RowText_HasSevenTabSeparatedFields()
    {
        var item = Create(1, "fatal: bad\r\nsecond line", "fetch");

        var fields = item.RowText.Split('\t');

        Assert.Equal(7, fields.Length);
        Assert.Equal("42 ms", fields[1]);
        Assert.Equal("1", fields[2]);
        Assert.Equal("demo", fields[3]);
        Assert.Equal("git fetch", fields[4]);
        Assert.Equal(@"C:\repo", fields[5]);
        Assert.Equal("fatal: bad second line", fields[6]);
    }

    [Fact]
    public void ExitText_ShowsCancelledWithoutExitCode()
    {
        Assert.Equal("cancelled", Create(null, null, "fetch").ExitText);
    }

    [Fact]
    public void HasError_IsFalseForBlankError()
    {
        Assert.False(Create(0, "  ", "status").HasError);
        Assert.True(Create(1, "boom", "status").HasError);
    }

    [Fact]
    public void DisplayCommand_HidesLeadingDefaultOptionsButCopyTextKeepsThem()
    {
        var item = Create(0, null, "-c", "core.quotepath=false", "-c", "color.ui=false", "log", "-n", "5");

        Assert.Equal("log -n 5", item.DisplayCommand);
        Assert.Equal("git -c core.quotepath=false -c color.ui=false log -n 5", item.CopyText);
        Assert.StartsWith("git -c core.quotepath=false", item.RowText.Split('\t')[4], StringComparison.Ordinal);
    }

    [Fact]
    public void DisplayCommand_KeepsOtherOptions()
    {
        var item = Create(0, null, "-c", "core.quotepath=false", "-c", "user.name=x", "log");

        Assert.Equal("-c user.name=x log", item.DisplayCommand);
    }
}
