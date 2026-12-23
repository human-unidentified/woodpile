using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class StatusPaceTests
{
    private static readonly TimeSpan LongAgo = TimeSpan.FromHours(1);
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(2);

    [Theory]
    [InlineData(50, 5)]
    [InlineData(2_000, 20)]
    [InlineData(20_000, 60)]
    public void NextDelay_GrowsWithTheDuration(int lastMilliseconds, int expectedSeconds) =>
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), StatusPace.NextDelay(TimeSpan.FromMilliseconds(lastMilliseconds)));

    [Fact]
    public void ManyChanges_StartOneWait()
    {
        var pace = new StatusPace();

        Assert.Equal(TimeSpan.FromSeconds(3), pace.Request(TimeSpan.FromSeconds(2), paused: false));
        Assert.Null(pace.Request(LongAgo, paused: false));
    }

    [Fact]
    public void ChangeDuringASlowStatus_WaitsForItsEndAndThenForThePace()
    {
        var pace = new StatusPace();
        Assert.Equal(TimeSpan.Zero, pace.Request(LongAgo, paused: false));
        Assert.True(pace.Start(paused: false));

        Assert.Null(pace.Request(LongAgo, paused: false));
        Assert.Equal(TimeSpan.FromSeconds(20), pace.Finish(Slow, paused: false));
        Assert.True(pace.Start(paused: false));
        Assert.Null(pace.Finish(Slow, paused: false));
    }

    [Fact]
    public void PausedChange_RunsOnceAtOnceAfterThePause()
    {
        var pace = new StatusPace();
        Assert.Null(pace.Request(LongAgo, paused: true));
        Assert.Null(pace.Request(LongAgo, paused: true));

        Assert.Equal(TimeSpan.Zero, pace.Resume());
        Assert.True(pace.Start(paused: false));
        Assert.Null(pace.Finish(Slow, paused: false));
        Assert.Null(pace.Resume());
    }

    [Fact]
    public void WaitThatEndsInThePause_KeepsTheChange()
    {
        var pace = new StatusPace();
        pace.Request(TimeSpan.Zero, paused: false);

        Assert.False(pace.Start(paused: true));
        Assert.Equal(TimeSpan.Zero, pace.Resume());
    }

    [Fact]
    public void Resume_DuringAnOlderStatus_RunsAgainWithoutTheLongWait()
    {
        var pace = new StatusPace();
        pace.Request(LongAgo, paused: false);
        pace.Start(paused: false);
        pace.Request(LongAgo, paused: true);

        Assert.Null(pace.Resume());
        Assert.Equal(TimeSpan.Zero, pace.Finish(Slow, paused: false));
    }

    [Fact]
    public void StatusThatEndsInThePause_StartsNoWait()
    {
        var pace = new StatusPace();
        pace.Request(LongAgo, paused: false);
        pace.Start(paused: false);
        pace.Request(LongAgo, paused: true);

        Assert.Null(pace.Finish(Slow, paused: true));
        Assert.Equal(TimeSpan.Zero, pace.Resume());
    }
}
