using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App.Fakes;

internal sealed class InlineUiTimer(Action tick) : IUiTimer
{
    public TimeSpan Interval { get; set; }

    public bool IsEnabled { get; private set; }

    public int StartCount { get; private set; }

    public void Start()
    {
        IsEnabled = true;
        StartCount++;
    }

    public void Stop() => IsEnabled = false;

    public void Tick() => tick();
}
