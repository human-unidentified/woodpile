using Woodpile.App.ViewModels;
using Woodpile.Tests.App.Fakes;

namespace Woodpile.Tests.App;

public sealed class StaleContentTimerTests
{
    private readonly InlineUiDispatcher _ui = new();
    private readonly StaleContentTimer _timer;
    private int _clears;

    public StaleContentTimerTests() => _timer = new StaleContentTimer(_ui, () => _clears++);

    [Fact]
    public void WithNoLimitThatRuns_NothingWaits()
    {
        Assert.True(_timer.LimitFor(TestContext.Current.CancellationToken).IsCompleted);
        _timer.Start();
        _timer.Stop();
        Assert.True(_timer.LimitFor(TestContext.Current.CancellationToken).IsCompleted);
    }

    [Fact]
    public void AtTheLimit_ALoadThatHasItsContent_ReplacesTheOldOne()
    {
        _timer.Start();
        var limit = _timer.LimitFor(TestContext.Current.CancellationToken);
        Assert.False(limit.IsCompleted);

        _ui.Timers[0].Tick();

        Assert.True(limit.IsCompleted);
        Assert.Equal(0, _clears);
    }

    [Fact]
    public void AtTheLimit_ACancelledLoad_DoesNotKeepTheOldContent()
    {
        using var load = new CancellationTokenSource();
        _timer.Start();
        _ = _timer.LimitFor(load.Token);
        load.Cancel();

        _ui.Timers[0].Tick();

        Assert.Equal(1, _clears);
    }

    [Fact]
    public void IsRunning_TracksTheLimit()
    {
        Assert.False(_timer.IsRunning);
        _timer.Start();
        Assert.True(_timer.IsRunning);
        _ui.Timers[0].Tick();
        Assert.False(_timer.IsRunning);
    }

    [Fact]
    public void Stop_EndsTheWait()
    {
        _timer.Start();
        var limit = _timer.LimitFor(TestContext.Current.CancellationToken);

        _timer.Stop();

        Assert.True(limit.IsCompleted);
    }
}
