using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App.Fakes;

internal sealed class InlineUiTimer(Action tick) : IUiTimer
{
    public TimeSpan Interval { get; set; }

    public bool IsEnabled { get; private set; }

    public void Start() => IsEnabled = true;

    public void Stop() => IsEnabled = false;

    public void Tick() => tick();
}
