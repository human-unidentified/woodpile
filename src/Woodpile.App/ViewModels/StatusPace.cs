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

    private TimeSpan _delay = Shortest;
    private bool _isNeeded;
    private bool _isWaiting;
    private bool _isRunning;
    private bool _runAgainAtOnce;

    public static TimeSpan NextDelay(TimeSpan lastDuration) =>
        TimeSpan.FromTicks(Math.Clamp(lastDuration.Ticks * 10, Shortest.Ticks, Longest.Ticks));

    /// <summary>A file changed.</summary>
    public TimeSpan? Request(TimeSpan sinceLastStatus, bool paused)
    {
        _isNeeded = true;
        if (paused || _isWaiting || _isRunning)
        {
            return null;
        }

        _isWaiting = true;
        return sinceLastStatus >= _delay ? TimeSpan.Zero : _delay - sinceLastStatus;
    }

    /// <summary>The user is back. A new wait replaces the current one.</summary>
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
    public bool Start(bool paused)
    {
        _isWaiting = false;
        if (paused || !_isNeeded)
        {
            return false;
        }

        _isNeeded = false;
        _isRunning = true;
        return true;
    }

    public TimeSpan? Finish(TimeSpan duration, bool paused)
    {
        _isRunning = false;
        _delay = NextDelay(duration);
        var atOnce = _runAgainAtOnce;
        _runAgainAtOnce = false;
        if (paused || !_isNeeded)
        {
            return null;
        }

        _isWaiting = true;
        return atOnce ? TimeSpan.Zero : _delay;
    }
}
