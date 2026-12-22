using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class ProgressStopTextTests
{
    [Fact]
    public void ForStop_Network_SaysLocalFilesDoNotChange()
    {
        var prompt = ProgressStopText.ForStop(ProgressKind.Network, "Fetching", hasStep: false);

        Assert.Equal("Stop fetching?", prompt.Question);
        Assert.Equal("Stop", prompt.ConfirmText);
        Assert.Contains("do not change", prompt.Detail);
    }

    [Fact]
    public void ForStop_Local_WaitsForGit()
    {
        var prompt = ProgressStopText.ForStop(ProgressKind.Local, "Reword commit", hasStep: false);

        Assert.Equal("Stop reword commit?", prompt.Question);
        Assert.Equal("Stop after this step", prompt.ConfirmText);
        Assert.Contains("waits until git finishes", prompt.Detail);
    }

    [Fact]
    public void ForStop_LocalWithStep_AsksAboutCurrentStep()
    {
        var prompt = ProgressStopText.ForStop(ProgressKind.Local, "Creating worktree", hasStep: true);

        Assert.Equal("Stop after the current step?", prompt.Question);
        Assert.Equal("Stop after this step", prompt.ConfirmText);
    }

    [Fact]
    public void ForClose_OneNetworkTab_OffersStopAndClose()
    {
        var prompt = ProgressStopText.ForClose([("Fetching", "repo", ProgressKind.Network)], wholeWindow: true);

        Assert.Equal("Close Woodpile", prompt.Title);
        Assert.Equal("A fetch is running in repo. Stop it and close Woodpile?", prompt.Question);
        Assert.Equal("Stop and close", prompt.ConfirmText);
    }

    [Fact]
    public void ForClose_OneLocalTab_WaitsForGit()
    {
        var prompt = ProgressStopText.ForClose([("Committing", "repo", ProgressKind.Local)], wholeWindow: true);

        Assert.Equal("A commit is changing files in repo.", prompt.Question);
        Assert.Equal("Wait and close", prompt.ConfirmText);
        Assert.Equal("Woodpile will wait until git finishes, then close Woodpile.", prompt.Detail);
    }

    [Fact]
    public void ForClose_UnknownLocalOperation_UsesNeutralText()
    {
        var prompt = ProgressStopText.ForClose([("Creating worktree", "repo", ProgressKind.Local)], wholeWindow: true);

        Assert.Equal("An operation is changing files in repo.", prompt.Question);
    }

    [Fact]
    public void ForClose_SeveralTabs_CountsTabs()
    {
        var running = new List<(string Operation, string Tab, ProgressKind Kind)>
        {
            ("Fetching", "a", ProgressKind.Network),
            ("Committing", "b", ProgressKind.Local),
            ("Pushing", "c", ProgressKind.Network),
        };

        var prompt = ProgressStopText.ForClose(running, wholeWindow: true);

        Assert.Equal("Git operations are running in 3 tabs.", prompt.Question);
        Assert.Equal("Wait and close", prompt.ConfirmText);
    }

    [Fact]
    public void ForClose_SeveralNetworkTabs_StopsThem()
    {
        var running = new List<(string Operation, string Tab, ProgressKind Kind)>
        {
            ("Fetching", "a", ProgressKind.Network),
            ("Pushing", "b", ProgressKind.Network),
        };

        var prompt = ProgressStopText.ForClose(running, wholeWindow: true);

        Assert.Equal("Stop and close", prompt.ConfirmText);
    }

    [Fact]
    public void ForClose_Tab_UsesTabWording()
    {
        var prompt = ProgressStopText.ForClose([("Committing", "repo", ProgressKind.Local)], wholeWindow: false);

        Assert.Equal("Close tab", prompt.Title);
        Assert.Equal("Wait and close tab", prompt.ConfirmText);
    }

    [Fact]
    public void ForStop_Rewrite_MentionsAbortAndBackup()
    {
        var prompt = ProgressStopText.ForStop(ProgressKind.Rewrite, "Rebase", hasStep: false);

        Assert.Contains("abort the rebase", prompt.Detail);
        Assert.Contains("backup", prompt.Detail);
    }
}
