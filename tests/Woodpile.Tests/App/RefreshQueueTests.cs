using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.App;

public sealed class RefreshQueueTests
{
    [Fact]
    public void Changes_StartOneLoop()
    {
        var queue = new RefreshQueue();

        Assert.True(queue.Add(RepoChangeKind.Status));
        Assert.False(queue.Add(RepoChangeKind.Refs));
        Assert.Equal(RepoChangeKind.Status | RepoChangeKind.Refs, queue.Take());
        Assert.Equal(RepoChangeKind.None, queue.Take());
        Assert.False(queue.Finish());
        Assert.True(queue.Add(RepoChangeKind.Status));
    }

    [Fact]
    public void ChangeAfterTheLastTake_StartsTheLoopAgain()
    {
        var queue = new RefreshQueue();
        queue.Add(RepoChangeKind.Status);
        queue.Take();
        queue.Add(RepoChangeKind.Refs);

        Assert.True(queue.Finish());
        Assert.Equal(RepoChangeKind.Refs, queue.Take());
    }

    [Fact]
    public void PausedChanges_StartOneLoopAfterThePause()
    {
        var queue = new RefreshQueue();
        Assert.False(queue.SetPaused(true));
        Assert.False(queue.Add(RepoChangeKind.Status));
        Assert.False(queue.Add(RepoChangeKind.Refs));

        Assert.True(queue.SetPaused(false));
        Assert.Equal(RepoChangeKind.Status | RepoChangeKind.Refs, queue.Take());
    }

    [Fact]
    public void PauseDuringTheLoop_EndsItAndKeepsTheChange()
    {
        var queue = new RefreshQueue();
        queue.Add(RepoChangeKind.Status);
        queue.SetPaused(true);

        Assert.Equal(RepoChangeKind.None, queue.Take());
        Assert.False(queue.Finish());
        Assert.True(queue.SetPaused(false));
    }

    [Fact]
    public void PauseWithoutChanges_StartsNothing()
    {
        var queue = new RefreshQueue();
        queue.SetPaused(true);

        Assert.False(queue.SetPaused(false));
    }
}
