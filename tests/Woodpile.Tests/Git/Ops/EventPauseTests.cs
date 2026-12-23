using Woodpile.Git.Ops;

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
}
