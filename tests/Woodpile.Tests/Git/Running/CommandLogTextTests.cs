using Woodpile.Git.Running;

namespace Woodpile.Tests.Git.Running;

public sealed class CommandLogTextTests
{
    private static string Join(params string[] arguments) => CommandLogText.Join(arguments);

    [Fact]
    public void CopyText_IsGitWithQuotedArguments()
    {
        var copyText = CommandLogText.CopyText(Join("commit", "-m", "two words"));

        Assert.Equal("git commit -m \"two words\"", copyText);
    }

    [Fact]
    public void RowText_HasSevenTabSeparatedFields()
    {
        var rowText = CommandLogText.RowText(
            "12:00:00",
            "42 ms",
            CommandLogText.ExitText(1),
            "demo",
            CommandLogText.CopyText(Join("fetch")),
            @"C:\repo",
            CommandLogText.ErrorText("fatal: bad\r\nsecond line"));

        var fields = rowText.Split('\t');

        Assert.Equal(7, fields.Length);
        Assert.Equal("42 ms", fields[1]);
        Assert.Equal("1", fields[2]);
        Assert.Equal("demo", fields[3]);
        Assert.Equal("git fetch", fields[4]);
        Assert.Equal(@"C:\repo", fields[5]);
        Assert.Equal("fatal: bad second line", fields[6]);
    }

    [Fact]
    public void ProgressCommandLine_ShowsDollarGitWithoutDefaultOptions()
    {
        var line = CommandLogText.ProgressCommandLine(
            ["-c", "core.quotepath=false", "-c", "color.ui=false", "fetch", "--all", "--prune", "--progress"]);

        Assert.Equal("$ git fetch --all --prune --progress\n", line);
    }

    [Fact]
    public void ProgressCommandLine_QuotesArgumentsAndHidesUrlPassword()
    {
        var line = CommandLogText.ProgressCommandLine(
            ["clone", "https://user:secret@example.com/repo.git", "my folder"]);

        Assert.Equal("$ git clone https://***@example.com/repo.git \"my folder\"\n", line);
        Assert.DoesNotContain("secret", line, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgressExitLine_ShowsExitCode()
    {
        Assert.Equal("Exit code 128\n", CommandLogText.ProgressExitLine(128));
    }

    [Fact]
    public void ExitText_ShowsCancelledWithoutExitCode()
    {
        Assert.Equal("cancelled", CommandLogText.ExitText(null));
    }

    [Fact]
    public void ErrorText_IsEmptyForBlankError()
    {
        Assert.Equal(string.Empty, CommandLogText.ErrorText("  "));
        Assert.Equal("boom", CommandLogText.ErrorText(" boom "));
    }

    [Fact]
    public void DisplayCommand_HidesLeadingDefaultOptionsButCopyTextKeepsThem()
    {
        var command = Join("-c", "core.quotepath=false", "-c", "color.ui=false", "log", "-n", "5");

        Assert.Equal("log -n 5", CommandLogText.DisplayCommand(command));
        Assert.Equal(
            "git -c core.quotepath=false -c color.ui=false log -n 5",
            CommandLogText.CopyText(command));
    }

    [Fact]
    public void DisplayCommand_KeepsOtherOptions()
    {
        var command = Join("-c", "core.quotepath=false", "-c", "user.name=x", "log");

        Assert.Equal("-c user.name=x log", CommandLogText.DisplayCommand(command));
    }
}
