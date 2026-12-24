namespace Woodpile.App.ViewModels;

/// <summary>
/// Decides when the background status of one worktree runs: one at a time, and a slow one less often.
/// Each method returns the wait before the next status, or null when no new wait must start.
/// Use it on the UI thread.
/// </summary>
public sealed class StatusPace
{
    private static readonly TimeSpan Shortest = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(60);

    private TimeSpan _lastDuration;
    private bool _isNeeded;
    private bool _isWaiting;
    private bool _isRunning;
    private bool _runAgainAtOnce;

    public static TimeSpan NextDelay(TimeSpan lastDuration, RefreshMode mode) =>
        TimeSpan.FromTicks(Math.Clamp(lastDuration.Ticks * (mode == RefreshMode.AtOnce ? 10 : 20), Shortest.Ticks, Longest.Ticks));

    /// <summary>A file changed.</summary>
    public TimeSpan? Request(TimeSpan sinceLastStatus, RefreshMode mode)
    {
        _isNeeded = true;
        if (mode == RefreshMode.Paused || _isWaiting || _isRunning)
        {
            return null;
        }

        _isWaiting = true;
        var delay = NextDelay(_lastDuration, mode);
        return sinceLastStatus >= delay ? TimeSpan.Zero : delay - sinceLastStatus;
    }

    /// <summary>The user sees the view again. A new wait replaces the current one.</summary>
    public TimeSpan? Resume()
    {
        if (!_isNeeded)
        {
            return null;
        }

        if (_isRunning)
        {
            _runAgainAtOnce = true;
            return null;
        }

        _isWaiting = true;
        return TimeSpan.Zero;
    }

    /// <summary>The wait is over.</summary>
    /// <returns>False when no status must run now.</returns>
    public bool Start(RefreshMode mode)
    {
        _isWaiting = false;
        if (mode == RefreshMode.Paused || !_isNeeded)
        {
            return false;
        }

        _isNeeded = false;
        _isRunning = true;
        return true;
    }

    public TimeSpan? Finish(TimeSpan duration, RefreshMode mode)
    {
        _isRunning = false;
        _lastDuration = duration;
        var atOnce = _runAgainAtOnce;
        _runAgainAtOnce = false;
        if (mode == RefreshMode.Paused || !_isNeeded)
        {
            return null;
        }

        _isWaiting = true;
        return atOnce ? TimeSpan.Zero : NextDelay(duration, mode);
    }
}
