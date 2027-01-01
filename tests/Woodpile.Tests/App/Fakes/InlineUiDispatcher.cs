using System.Collections.Concurrent;
using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App.Fakes;

/// <summary>
/// Runs the UI work on the calling thread, or on <see cref="UiContext"/> when it is set. A test ticks the
/// timers itself.
/// </summary>
internal sealed class InlineUiDispatcher : IUiDispatcher
{
    // A file watcher posts from its own thread.
    private readonly ConcurrentQueue<Action> _queued = new();
    private readonly ConcurrentQueue<Action> _background = new();
    private int _resultInvokes;

    /// <summary>True keeps posted work until the test calls <see cref="RunPosted"/>.</summary>
    public bool HoldPosts { get; init; }

    public List<InlineUiTimer> Timers { get; } = [];

    public List<(Task Task, string Context)> Observed { get; } = [];

    /// <summary>False acts as a thread that is not the UI thread, so posted work waits.</summary>
    public bool HasAccess { get; set; } = true;

    /// <summary>
    /// The thread of <see cref="UiThread"/>. Set it when a test reads models that background work fills.
    /// Posted and invoked work moves to it.
    /// </summary>
    public SynchronizationContext? UiContext { get; init; }

    private bool IsOffUiThread => UiContext is not null && SynchronizationContext.Current != UiContext;

    public bool CheckAccess() => HasAccess && !IsOffUiThread;

    public void Post(Action action)
    {
        if (HoldPosts || !HasAccess)
        {
            _queued.Enqueue(action);
        }
        else if (IsOffUiThread)
        {
            UiContext!.Post(_ => action(), null);
        }
        else
        {
            action();
        }
    }

    // Never at once: the caller continues first.
    public void PostInBackground(Action action) => _background.Enqueue(action);

    public int PostedCount => _queued.Count + _background.Count;

    /// <summary>Runs the background work when no other work waits.</summary>
    public void RunPosted()
    {
        while (_queued.TryDequeue(out var action) || _background.TryDequeue(out action))
        {
            action();
        }
    }

    /// <summary>True keeps the next invoked action until the test runs <see cref="HeldInvoke"/>.</summary>
    public bool HoldNextInvoke { get; set; }

    public Action? HeldInvoke { get; private set; }

    public Task InvokeAsync(Action action)
    {
        if (HoldNextInvoke)
        {
            HoldNextInvoke = false;
            var done = new TaskCompletionSource();
            HeldInvoke = () =>
            {
                action();
                done.SetResult();
            };
            return done.Task;
        }

        if (IsOffUiThread)
        {
            return OnUiThreadAsync(() =>
            {
                action();
                return true;
            });
        }

        action();
        return Task.CompletedTask;
    }

    /// <summary>Gets the task of each asynchronous invoke after its synchronous part.</summary>
    public Action<Task>? AsyncInvoked { get; set; }

    public Task InvokeAsync(Func<Task> action)
    {
        return IsOffUiThread ? OnUiThreadAsync(Start).Unwrap() : Start();

        Task Start()
        {
            var task = action();
            AsyncInvoked?.Invoke(task);
            return task;
        }
    }

    /// <summary>How many calls asked for a result.</summary>
    public int ResultInvokes => Volatile.Read(ref _resultInvokes);

    public Task<T> InvokeAsync<T>(Func<T> action)
    {
        Interlocked.Increment(ref _resultInvokes);
        return IsOffUiThread ? OnUiThreadAsync(action) : Task.FromResult(action());
    }

    private Task<T> OnUiThreadAsync<T>(Func<T> action)
    {
        var posted = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        UiContext!.Post(
            _ =>
            {
                try
                {
                    posted.SetResult(action());
                }
                catch (Exception exception)
                {
                    posted.SetException(exception);
                }
            },
            null);
        return posted.Task;
    }

    public IUiTimer CreateTimer(TimeSpan interval, Action tick)
    {
        var timer = new InlineUiTimer(tick) { Interval = interval };
        Timers.Add(timer);
        return timer;
    }

    public int ObservedCount
    {
        get
        {
            lock (Observed)
            {
                return Observed.Count;
            }
        }
    }

    /// <summary>Waits for the work that the view model started and did not await, also for work that this work starts.</summary>
    public Task WaitForObservedAsync() => WaitForObservedAsync(0);

    public async Task WaitForObservedAsync(int from)
    {
        var done = from;
        while (true)
        {
            Task[] pending;
            lock (Observed)
            {
                pending = [.. Observed.Skip(done).Select(observed => observed.Task)];
                done = Observed.Count;
            }

            if (pending.Length == 0)
            {
                return;
            }

            await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    public void Observe(Task task, string context)
    {
        lock (Observed)
        {
            Observed.Add((task, context));
        }
    }
}
