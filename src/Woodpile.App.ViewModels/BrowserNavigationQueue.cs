namespace Woodpile.App.ViewModels;

/// <summary>
/// Serializes path navigation for one Browse files window. A newer request supersedes and cancels the
/// current one, and the queue waits for initialization before the first navigation.
/// </summary>
internal sealed class BrowserNavigationQueue
{
    private readonly Func<Task> _initialize;
    private readonly Func<BrowserNavigationRequest, CancellationToken, Task<BrowserPathSelection>> _navigate;
    private readonly object _gate = new();
    private TaskCompletionSource _signal = NewSignal();
    private Pending? _pending;
    private Pending? _active;
    private CancellationTokenSource? _activeCancellation;
    private bool _started;
    private bool _closed;
    private Task _runner = Task.CompletedTask;

    public BrowserNavigationQueue(
        Func<Task> initialize,
        Func<BrowserNavigationRequest, CancellationToken, Task<BrowserPathSelection>> navigate)
    {
        _initialize = initialize;
        _navigate = navigate;
    }

    public Task Completion => _runner;

    // Lets a concurrency test post a request exactly when a pending request becomes active.
    internal Action? AfterPendingTaken { get; set; }

    public void Start()
    {
        lock (_gate)
        {
            if (_started || _closed)
            {
                return;
            }

            _started = true;
            _runner = RunAsync();
        }
    }

    public Task<BrowserPathSelection> Post(BrowserNavigationRequest request)
    {
        Pending pending;
        lock (_gate)
        {
            if (_closed)
            {
                return Task.FromResult(BrowserPathSelection.Superseded);
            }

            _pending?.Completion.TrySetResult(BrowserPathSelection.Superseded);
            pending = new Pending(request);
            _pending = pending;
            if (_active is { } active)
            {
                active.Completion.TrySetResult(BrowserPathSelection.Superseded);
                _activeCancellation?.Cancel();
            }

            _signal.TrySetResult();
            if (!_started)
            {
                _started = true;
                _runner = RunAsync();
            }
        }

        return pending.Completion.Task;
    }

    public void Close()
    {
        Pending? pending;
        Pending? active;
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            pending = _pending;
            _pending = null;
            active = _active;
            active?.Completion.TrySetResult(BrowserPathSelection.Superseded);
            _activeCancellation?.Cancel();
            _signal.TrySetResult();
        }

        pending?.Completion.TrySetResult(BrowserPathSelection.Superseded);
    }

    private async Task RunAsync()
    {
        try
        {
            await _initialize();
        }
        catch (Exception exception)
        {
            Fail(exception);
            throw;
        }

        while (true)
        {
            Pending? next;
            CancellationTokenSource? cancellation = null;
            Task? signal = null;
            lock (_gate)
            {
                if (_closed)
                {
                    return;
                }

                next = _pending;
                if (next is not null)
                {
                    _pending = null;
                    cancellation = new CancellationTokenSource();
                    _active = next;
                    _activeCancellation = cancellation;
                }
                else
                {
                    if (_signal.Task.IsCompleted)
                    {
                        _signal = NewSignal();
                    }

                    signal = _signal.Task;
                }
            }

            if (next is null)
            {
                await signal!;
                continue;
            }

            using var activeCancellation = cancellation!;
            AfterPendingTaken?.Invoke();
            if (activeCancellation.IsCancellationRequested)
            {
                Complete(next, BrowserPathSelection.Superseded);
                continue;
            }

            BrowserPathSelection result;
            try
            {
                result = await _navigate(next.Request, activeCancellation.Token);
            }
            catch (OperationCanceledException) when (activeCancellation.IsCancellationRequested)
            {
                result = BrowserPathSelection.Superseded;
            }
            catch (Exception exception)
            {
                FailActive(next, exception);
                continue;
            }

            Complete(next, result);
        }
    }

    private void Complete(Pending pending, BrowserPathSelection result)
    {
        lock (_gate)
        {
            pending.Completion.TrySetResult(result);
            if (ReferenceEquals(_active, pending))
            {
                _active = null;
                _activeCancellation = null;
            }
        }
    }

    private void FailActive(Pending pending, Exception exception)
    {
        lock (_gate)
        {
            pending.Completion.TrySetException(exception);
            if (ReferenceEquals(_active, pending))
            {
                _active = null;
                _activeCancellation = null;
            }
        }
    }

    private void Fail(Exception exception)
    {
        Pending? pending;
        lock (_gate)
        {
            if (_closed)
            {
                pending = null;
            }
            else
            {
                _closed = true;
                pending = _pending;
                _pending = null;
                _signal.TrySetResult();
            }
        }

        pending?.Completion.TrySetException(exception);
    }

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Pending(BrowserNavigationRequest request)
    {
        public BrowserNavigationRequest Request { get; } = request;

        public TaskCompletionSource<BrowserPathSelection> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
