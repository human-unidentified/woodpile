using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

public sealed class EventPauseTests
{
    [Fact]
    public void Next_WaitsForAQuietMomentButNotForever()
    {
        var pause = new EventPause();

        Assert.Equal(300, pause.Next(10_000));
        Assert.Equal(300, pause.Next(11_700));
        Assert.Equal(100, pause.Next(11_900));
        Assert.Equal(0, pause.Next(12_500));

        pause.Reset();
        Assert.Equal(300, pause.Next(12_600));
    }

    [Fact]
    public void Next_WithTimeProvider_ReadsItsTimestamp()
    {
        var pause = new EventPause();
        var time = new ManualTimeProvider();

        Assert.Equal(300, pause.Next(time));
        time.Advance(TimeSpan.FromMilliseconds(1700));
        Assert.Equal(300, pause.Next(time));
        time.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(100, pause.Next(time));
        time.Advance(TimeSpan.FromMilliseconds(600));
        Assert.Equal(0, pause.Next(time));

        pause.Reset();
        Assert.Equal(300, pause.Next(time));
    }
}
