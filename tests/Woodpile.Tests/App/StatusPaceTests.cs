using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class StatusPaceTests
{
    private static readonly TimeSpan LongAgo = TimeSpan.FromHours(1);
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(2);

    [Theory]
    [InlineData(50, RefreshMode.AtOnce, 5)]
    [InlineData(2_000, RefreshMode.AtOnce, 20)]
    [InlineData(20_000, RefreshMode.AtOnce, 60)]
    [InlineData(50, RefreshMode.Slow, 5)]
    [InlineData(2_000, RefreshMode.Slow, 40)]
    [InlineData(20_000, RefreshMode.Slow, 60)]
    public void NextDelay_GrowsWithTheDuration(int lastMilliseconds, RefreshMode mode, int expectedSeconds) =>
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), StatusPace.NextDelay(TimeSpan.FromMilliseconds(lastMilliseconds), mode));

    [Fact]
    public void ManyChanges_StartOneWait()
    {
        var pace = new StatusPace();

        Assert.Equal(TimeSpan.FromSeconds(3), pace.Request(TimeSpan.FromSeconds(2), RefreshMode.AtOnce));
        Assert.Null(pace.Request(LongAgo, RefreshMode.AtOnce));
    }

    [Fact]
    public void ChangeDuringASlowStatus_WaitsForItsEndAndThenForThePace()
    {
        var pace = new StatusPace();
        Assert.Equal(TimeSpan.Zero, pace.Request(LongAgo, RefreshMode.AtOnce));
        Assert.True(pace.Start(RefreshMode.AtOnce));

        Assert.Null(pace.Request(LongAgo, RefreshMode.AtOnce));
        Assert.Equal(TimeSpan.FromSeconds(20), pace.Finish(Slow, RefreshMode.AtOnce));
        Assert.True(pace.Start(RefreshMode.AtOnce));
        Assert.Null(pace.Finish(Slow, RefreshMode.AtOnce));
    }

    [Fact]
    public void PausedChange_RunsOnceAtOnceAfterThePause()
    {
        var pace = new StatusPace();
        Assert.Null(pace.Request(LongAgo, RefreshMode.Paused));
        Assert.Null(pace.Request(LongAgo, RefreshMode.Paused));

        Assert.Equal(TimeSpan.Zero, pace.Resume());
        Assert.True(pace.Start(RefreshMode.AtOnce));
        Assert.Null(pace.Finish(Slow, RefreshMode.AtOnce));
        Assert.Null(pace.Resume());
    }

    [Fact]
    public void WaitThatEndsInThePause_KeepsTheChange()
    {
        var pace = new StatusPace();
        pace.Request(TimeSpan.Zero, RefreshMode.AtOnce);

        Assert.False(pace.Start(RefreshMode.Paused));
        Assert.Equal(TimeSpan.Zero, pace.Resume());
    }

    [Fact]
    public void Resume_DuringAnOlderStatus_RunsAgainWithoutTheLongWait()
    {
        var pace = new StatusPace();
        pace.Request(LongAgo, RefreshMode.AtOnce);
        pace.Start(RefreshMode.AtOnce);
        pace.Request(LongAgo, RefreshMode.Paused);

        Assert.Null(pace.Resume());
        Assert.Equal(TimeSpan.Zero, pace.Finish(Slow, RefreshMode.AtOnce));
    }

    [Fact]
    public void StatusThatEndsInThePause_StartsNoWait()
    {
        var pace = new StatusPace();
        pace.Request(LongAgo, RefreshMode.AtOnce);
        pace.Start(RefreshMode.AtOnce);
        pace.Request(LongAgo, RefreshMode.Paused);

        Assert.Null(pace.Finish(Slow, RefreshMode.Paused));
        Assert.Equal(TimeSpan.Zero, pace.Resume());
    }

    [Fact]
    public void SlowMode_ShowsTheFirstChangeAtOnceAndTheLastOneAfterThePause()
    {
        var pace = new StatusPace();
        Assert.Equal(TimeSpan.Zero, pace.Request(LongAgo, RefreshMode.Slow));
        Assert.True(pace.Start(RefreshMode.Slow));
        Assert.Null(pace.Request(LongAgo, RefreshMode.Slow));

        Assert.Equal(TimeSpan.FromSeconds(40), pace.Finish(Slow, RefreshMode.Slow));
        Assert.Null(pace.Request(TimeSpan.FromSeconds(1), RefreshMode.Slow));
        Assert.True(pace.Start(RefreshMode.Slow));
        Assert.Null(pace.Finish(Slow, RefreshMode.Slow));
        Assert.Equal(TimeSpan.FromSeconds(30), pace.Request(TimeSpan.FromSeconds(10), RefreshMode.Slow));
    }

    [Fact]
    public void FocusInTheMiddleOfASlowPause_RunsAtOnce()
    {
        var pace = new StatusPace();
        pace.Request(LongAgo, RefreshMode.Slow);
        pace.Start(RefreshMode.Slow);
        pace.Finish(Slow, RefreshMode.Slow);
        pace.Request(TimeSpan.FromSeconds(1), RefreshMode.Slow);

        Assert.Equal(TimeSpan.Zero, pace.Resume());
        Assert.True(pace.Start(RefreshMode.AtOnce));
    }
}
