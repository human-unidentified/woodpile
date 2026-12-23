using Avalonia;
using Avalonia.Threading;

namespace Woodpile.App;

/// <summary>
/// Runs the ticks of a DispatcherTimer. Avalonia loses an exception of a tick and never starts the timer again,
/// while IsEnabled stays true. Here the error goes to the crash dialog and the timer goes on.
/// </summary>
internal static class UiTimer
{
    public static void OnTick(this DispatcherTimer timer, Action tick)
    {
        var guarded = Guard(tick, Report);
        timer.Tick += (_, _) => guarded();
    }

    public static void RunOnce(Action action, TimeSpan delay) =>
        DispatcherTimer.RunOnce(Guard(action, Report), delay);

    internal static Action Guard(Action tick, Action<Exception> report) => () =>
    {
        try
        {
            tick();
        }
        catch (Exception exception)
        {
            report(exception);
        }
    };

    private static void Report(Exception exception) =>
        (Application.Current as App)?.ReportUiError(exception);
}
