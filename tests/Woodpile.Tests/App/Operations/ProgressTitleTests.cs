using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class ProgressTitleTests
{
    [Fact]
    public void NamedTitles_HaveTheirExactTexts()
    {
        Assert.Equal(("Pushing", "Push failed", "Push cancelled"), (ProgressTitle.Push.Running, ProgressTitle.Push.Failed, ProgressTitle.Push.Cancelled));
        Assert.Equal(("Pulling", "Pull failed", "Pull cancelled"), (ProgressTitle.Pull.Running, ProgressTitle.Pull.Failed, ProgressTitle.Pull.Cancelled));
        Assert.Equal(("Fetching", "Fetch failed", "Fetch cancelled"), (ProgressTitle.Fetch.Running, ProgressTitle.Fetch.Failed, ProgressTitle.Fetch.Cancelled));
        Assert.Equal(("Committing", "Commit failed", "Commit cancelled"), (ProgressTitle.Commit.Running, ProgressTitle.Commit.Failed, ProgressTitle.Commit.Cancelled));
    }

    [Fact]
    public void For_AddsFailedToTheRunningText()
    {
        var title = ProgressTitle.For("Merging");

        Assert.Equal("Merging", title.Running);
        Assert.Equal("Merging failed", title.Failed);
        Assert.Equal("Merging cancelled", title.Cancelled);
    }

    [Theory]
    [InlineData("Delete failed", "Delete failed", "Delete cancelled")]
    [InlineData("Delete FAILED", "Delete FAILED", "Delete FAILED")]
    public void For_KeepsAFailedTitle(string running, string failed, string cancelled)
    {
        var title = ProgressTitle.For(running);

        Assert.Equal(failed, title.Failed);
        Assert.Equal(cancelled, title.Cancelled);
    }
}
