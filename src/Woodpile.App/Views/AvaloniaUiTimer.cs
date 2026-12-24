using Avalonia.Threading;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

internal sealed class AvaloniaUiTimer : IUiTimer
{
    private readonly DispatcherTimer _timer;

    public AvaloniaUiTimer(TimeSpan interval, Action tick)
    {
        _timer = new DispatcherTimer { Interval = interval };
        _timer.OnTick(tick);
    }

    public TimeSpan Interval
    {
        get => _timer.Interval;
        set => _timer.Interval = value;
    }

    public bool IsEnabled => _timer.IsEnabled;

    public void Start() => _timer.Start();

    public void Stop() => _timer.Stop();
}
