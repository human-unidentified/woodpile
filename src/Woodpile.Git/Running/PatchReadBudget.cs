namespace Woodpile.Git.Running;

public sealed class PatchReadBudget : IDisposable
{
    private readonly long _maxOutputBytes;
    private readonly int _maxLineBytes;
    private readonly CancellationTokenSource _timeoutSource = new();
    private readonly CancellationToken _timeoutToken;
    private readonly Timer _timer;
    private readonly object _gate = new();
    private long _usedOutputBytes;
    private bool _exhausted;
    private bool _timedOut;
    private bool _disposed;

    public PatchReadBudget(
        long maxOutputBytes = 16 * 1024 * 1024,
        int maxLineBytes = 256 * 1024,
        TimeSpan? timeout = null,
        int? maxFileBytes = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOutputBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLineBytes);
        var duration = timeout ?? TimeSpan.FromSeconds(30);
        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");
        }

        _maxOutputBytes = maxOutputBytes;
        _maxLineBytes = maxLineBytes;
        MaxFileBytes = maxFileBytes;
        _timeoutToken = _timeoutSource.Token;
        _timer = new Timer(OnTimeout, null, duration, Timeout.InfiniteTimeSpan);
    }

    public long MaxOutputBytes => _maxOutputBytes;

    public int MaxLineBytes => _maxLineBytes;

    /// <summary>The most patch bytes of one file. The read stops there and keeps the files before it.</summary>
    public int? MaxFileBytes { get; }

    public bool IsTimedOut
    {
        get
        {
            lock (_gate)
            {
                return _timedOut;
            }
        }
    }

    public CancellationToken TimeoutToken => _timeoutToken;

    internal bool IsExhausted
    {
        get
        {
            lock (_gate)
            {
                return _exhausted;
            }
        }
    }

    internal bool IsTerminal => IsTimedOut || IsExhausted;

    internal long UsedOutputBytes
    {
        get
        {
            lock (_gate)
            {
                return _usedOutputBytes;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _timer.Dispose();
        _timeoutSource.Cancel();
        _timeoutSource.Dispose();
    }

    internal int ReserveOutput(int count)
    {
        lock (_gate)
        {
            if (_exhausted)
            {
                return 0;
            }

            var remaining = _maxOutputBytes - _usedOutputBytes;
            if (count > remaining)
            {
                _usedOutputBytes = _maxOutputBytes;
                _exhausted = true;
                return (int)remaining;
            }

            _usedOutputBytes += count;
            return count;
        }
    }

    internal void MarkExhausted()
    {
        lock (_gate)
        {
            _exhausted = true;
        }
    }

    private void OnTimeout(object? state)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _timedOut = true;
        }

        try
        {
            _timeoutSource.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
