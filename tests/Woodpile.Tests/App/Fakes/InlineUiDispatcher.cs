using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App.Fakes;

/// <summary>Runs the UI work on the calling thread. A test ticks the timers itself.</summary>
internal sealed class InlineUiDispatcher : IUiDispatcher
{
    private readonly Queue<Action> _queued = new();

    /// <summary>True keeps posted work until the test calls <see cref="RunPosted"/>.</summary>
    public bool HoldPosts { get; init; }

    public List<InlineUiTimer> Timers { get; } = [];

    public List<(Task Task, string Context)> Observed { get; } = [];

    public bool CheckAccess() => true;

    public void Post(Action action)
    {
        if (HoldPosts)
        {
            _queued.Enqueue(action);
        }
        else
        {
            action();
        }
    }

    public void PostInBackground(Action action) => Post(action);

    public int PostedCount => _queued.Count;

    public void RunPosted()
    {
        while (_queued.TryDequeue(out var action))
        {
            action();
        }
    }

    public Task InvokeAsync(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    public Task InvokeAsync(Func<Task> action) => action();

    public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());

    public IUiTimer CreateTimer(TimeSpan interval, Action tick)
    {
        var timer = new InlineUiTimer(tick) { Interval = interval };
        Timers.Add(timer);
        return timer;
    }

    public void Observe(Task task, string context)
    {
        lock (Observed)
        {
            Observed.Add((task, context));
        }
    }
}
