using Woodpile.Git.Ops;

namespace Woodpile.Tests.Fixtures;

// The system clock that knows when a watcher has nothing left to do. A longer timer than the debounce, such as the
// one that drops the answers of git, fires only when a test calls ExpireLongTimers. So a test cannot pass only
// because an old answer expired.
internal sealed class WatcherClock : TimeProvider
{
    private static readonly TimeSpan LongestDebounce = TimeSpan.FromMilliseconds(EventPause.Milliseconds);

    private readonly object _gate = new();
    private readonly List<ClockTimer> _timers = [];
    private readonly Work _work;
    private int _busy;

    public WatcherClock() => _work = new Work(this);

    /// <summary>True when no debounce waits and no timer callback runs, also not its async part.</summary>
    public bool IsIdle
    {
        get
        {
            lock (_gate)
            {
                return _busy == 0;
            }
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ClockTimer(this, callback, state);
        lock (_gate)
        {
            _timers.Add(timer);
        }

        timer.Change(dueTime, period);
        return timer;
    }

    public void ExpireLongTimers()
    {
        ClockTimer[] due;
        lock (_gate)
        {
            due = [.. _timers.Where(timer => timer.IsLongArmed)];
        }

        Assert.NotEmpty(due);
        foreach (var timer in due)
        {
            timer.Expire();
        }
    }

    private void AddBusy(int count)
    {
        lock (_gate)
        {
            _busy += count;
        }
    }

    // An "async void" callback reports its start and its end to the current context.
    private sealed class Work(WatcherClock clock) : SynchronizationContext
    {
        public override void OperationStarted() => clock.AddBusy(1);

        public override void OperationCompleted() => clock.AddBusy(-1);
    }

    private sealed class ClockTimer : ITimer
    {
        private readonly WatcherClock _clock;
        private readonly TimerCallback _callback;
        private readonly object? _state;
        private readonly ITimer _timer;
        private bool _armed;

        public ClockTimer(WatcherClock clock, TimerCallback callback, object? state)
        {
            _clock = clock;
            _callback = callback;
            _state = state;
            _timer = System.CreateTimer(_ => Fire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        public bool IsLongArmed { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (_clock._gate)
            {
                IsLongArmed = dueTime > LongestDebounce;
                var armed = !IsLongArmed && dueTime != Timeout.InfiniteTimeSpan;
                SetArmed(armed);
                return _timer.Change(armed ? dueTime : Timeout.InfiniteTimeSpan, period);
            }
        }

        public void Expire()
        {
            lock (_clock._gate)
            {
                IsLongArmed = false;
                SetArmed(true);
            }

            Fire();
        }

        public void Dispose()
        {
            lock (_clock._gate)
            {
                IsLongArmed = false;
                SetArmed(false);
                _clock._timers.Remove(this);
            }

            _timer.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        // Called under the lock.
        private void SetArmed(bool armed)
        {
            if (armed != _armed)
            {
                _armed = armed;
                _clock._busy += armed ? 1 : -1;
            }
        }

        private void Fire()
        {
            lock (_clock._gate)
            {
                if (!_armed)
                {
                    return;
                }

                // The count of the armed timer now stands for the running callback.
                _armed = false;
            }

            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(_clock._work);
            try
            {
                _callback(_state);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
                _clock.AddBusy(-1);
            }
        }
    }
}
