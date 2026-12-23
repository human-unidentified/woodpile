namespace Woodpile.App.ViewModels;

public sealed class AutoFetchCoordinator
{
    private readonly object _gate = new();
    private readonly Dictionary<string, CancellationTokenSource> _running = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AutoFetchState> _states = new(StringComparer.OrdinalIgnoreCase);

    private TaskCompletionSource? _allStopped;

    public bool IsAnyRunning
    {
        get
        {
            lock (_gate)
            {
                return _running.Count > 0;
            }
        }
    }

    public AutoFetchState StateOf(string commonDir)
    {
        lock (_gate)
        {
            if (!_states.TryGetValue(commonDir, out var state))
            {
                _states[commonDir] = state = new AutoFetchState();
            }

            return state;
        }
    }

    public bool TryBegin(string commonDir, CancellationTokenSource cancellation)
    {
        lock (_gate)
        {
            return _running.TryAdd(commonDir, cancellation);
        }
    }

    public void End(string commonDir)
    {
        lock (_gate)
        {
            _running.Remove(commonDir);
            if (_running.Count == 0)
            {
                _allStopped?.TrySetResult();
                _allStopped = null;
            }
        }
    }

    public Task StopAllAsync()
    {
        lock (_gate)
        {
            if (_running.Count == 0)
            {
                return Task.CompletedTask;
            }

            foreach (var cancellation in _running.Values)
            {
                cancellation.Cancel();
            }

            _allStopped ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _allStopped.Task;
        }
    }

    public void CancelRunning(string commonDir)
    {
        // The lock keeps End from running, so the caller cannot dispose the source during Cancel.
        lock (_gate)
        {
            if (_running.TryGetValue(commonDir, out var cancellation))
            {
                cancellation.Cancel();
            }
        }
    }
}
