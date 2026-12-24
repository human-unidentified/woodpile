using System.Collections.Concurrent;

namespace Woodpile.Tests.App.Fakes;

/// <summary>
/// One thread for a test and for what the view model does after an await, as in the app. So a step of the
/// view model cannot go on while the test reads or clicks, and a timer tick can come before git answers.
/// </summary>
internal sealed class UiThread : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _posted = [];

    public static Task Run(Func<Task> test)
    {
        var previous = Current;
        var thread = new UiThread();
        SetSynchronizationContext(thread);
        try
        {
            var work = test();
            _ = work.ContinueWith(_ => thread._posted.CompleteAdding(), TaskScheduler.Default);
            foreach (var (callback, state) in thread._posted.GetConsumingEnumerable())
            {
                callback(state);
            }

            return work;
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        try
        {
            _posted.Add((d, state));
        }
        catch (InvalidOperationException)
        {
            // Work that is left after the end of the test.
            base.Post(d, state);
        }
    }
}
