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
    public void ForStop_Rewrite_MentionsAbortAndBackup()
    {
        var prompt = ProgressStopText.ForStop(ProgressKind.Rewrite, "Rebase", hasStep: false);

        Assert.Contains("abort the rebase", prompt.Detail);
        Assert.Contains("backup", prompt.Detail);
    }
}
