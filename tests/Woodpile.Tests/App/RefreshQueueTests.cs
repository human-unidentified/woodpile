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
        Assert.False(queue.SetMode(RefreshMode.Paused));
        Assert.False(queue.Add(RepoChangeKind.Status));
        Assert.False(queue.Add(RepoChangeKind.Refs));

        Assert.True(queue.SetMode(RefreshMode.AtOnce));
        Assert.Equal(RepoChangeKind.Status | RepoChangeKind.Refs, queue.Take());
    }

    [Fact]
    public void PauseDuringTheLoop_EndsItAndKeepsTheChange()
    {
        var queue = new RefreshQueue();
        queue.Add(RepoChangeKind.Status);
        queue.SetMode(RefreshMode.Paused);

        Assert.Equal(RepoChangeKind.None, queue.Take());
        Assert.False(queue.Finish());
        Assert.True(queue.SetMode(RefreshMode.AtOnce));
    }

    [Fact]
    public void PauseWithoutChanges_StartsNothing()
    {
        var queue = new RefreshQueue();
        queue.SetMode(RefreshMode.Paused);

        Assert.False(queue.SetMode(RefreshMode.AtOnce));
    }

    [Fact]
    public void SlowMode_HoldsTheChangesUntilThePauseEnds()
    {
        var queue = new RefreshQueue();
        queue.SetMode(RefreshMode.Slow);
        Assert.True(queue.Add(RepoChangeKind.Status));
        Assert.Equal(RepoChangeKind.Status, queue.Take());
        queue.Add(RepoChangeKind.Refs);

        var hold = queue.Hold();
        Assert.NotNull(hold);
        Assert.Equal(RepoChangeKind.None, queue.Take());
        Assert.False(queue.Finish());
        Assert.False(queue.Add(RepoChangeKind.Status));

        Assert.True(queue.EndHold(hold.Value));
        Assert.Equal(RepoChangeKind.Status | RepoChangeKind.Refs, queue.Take());
    }

    [Fact]
    public void SlowModeAfterAQuietPause_StartsTheNextChangeAtOnce()
    {
        var queue = new RefreshQueue();
        var hold = HoldAfterARefresh(queue);

        Assert.False(queue.EndHold(hold));
        Assert.True(queue.Add(RepoChangeKind.Status));
    }

    [Theory]
    [InlineData(RefreshMode.AtOnce)]
    [InlineData(RefreshMode.Paused)]
    public void ModeWithoutAPause_HoldsNothing(RefreshMode mode)
    {
        var queue = new RefreshQueue();
        queue.SetMode(mode);

        Assert.Null(queue.Hold());
    }

    [Fact]
    public void FocusInTheMiddleOfAHold_StartsTheLoopAtOnce()
    {
        var queue = new RefreshQueue();
        HoldAfterARefresh(queue);
        queue.Add(RepoChangeKind.Status);

        Assert.False(queue.SetMode(RefreshMode.Slow));
        Assert.True(queue.SetMode(RefreshMode.AtOnce));
    }

    [Fact]
    public void EndOfAnOldHold_DoesNotEndTheNewOne()
    {
        var queue = new RefreshQueue();
        var old = HoldAfterARefresh(queue);
        queue.SetMode(RefreshMode.AtOnce);
        HoldAfterARefresh(queue);
        queue.Add(RepoChangeKind.Status);

        Assert.False(queue.EndHold(old));
        Assert.Equal(RepoChangeKind.None, queue.Take());
    }

    [Fact]
    public void EndOfAHoldWhilePaused_StartsNothing()
    {
        var queue = new RefreshQueue();
        var hold = HoldAfterARefresh(queue);
        queue.Add(RepoChangeKind.Status);
        queue.SetMode(RefreshMode.Paused);

        Assert.False(queue.EndHold(hold));
        Assert.True(queue.SetMode(RefreshMode.Slow));
    }

    private static int HoldAfterARefresh(RefreshQueue queue)
    {
        queue.SetMode(RefreshMode.Slow);
        queue.Add(RepoChangeKind.Status);
        queue.Take();
        var hold = queue.Hold();
        queue.Finish();
        Assert.NotNull(hold);
        return hold.Value;
    }
}
