using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

/// <summary>Collects the changes of a repository for one refresh loop. While paused or held, it keeps them and starts no loop.</summary>
public sealed class RefreshQueue
{
    private readonly object _gate = new();
    private RepoChangeKind _pending;
    private RefreshMode _mode;
    private bool _isRunning;
    private bool _isHeld;
    private int _hold;

    private bool IsStopped => _isHeld || _mode == RefreshMode.Paused;

    /// <returns>True when the caller must start the loop.</returns>
    public bool Add(RepoChangeKind kind)
    {
        lock (_gate)
        {
            _pending |= kind;
            return TryStart();
        }
    }

    /// <summary>A new mode ends the hold.</summary>
    /// <returns>True when the caller must start the loop.</returns>
    public bool SetMode(RefreshMode mode)
    {
        lock (_gate)
        {
            if (_mode == mode)
            {
                return false;
            }

            _mode = mode;
            _isHeld = false;
            return TryStart();
        }
    }

    /// <returns>None when the loop must end.</returns>
    public RepoChangeKind Take()
    {
        lock (_gate)
        {
            if (IsStopped)
            {
                return RepoChangeKind.None;
            }

            var kind = _pending;
            _pending = RepoChangeKind.None;
            return kind;
        }
    }

    /// <summary>Call it after each refresh.</summary>
    /// <returns>The hold that the caller must end after the pause, or null when there is no pause.</returns>
    public int? Hold()
    {
        lock (_gate)
        {
            if (_mode != RefreshMode.Slow)
            {
                return null;
            }

            _isHeld = true;
            return ++_hold;
        }
    }

    /// <returns>True when the caller must start the loop.</returns>
    public bool EndHold(int hold)
    {
        lock (_gate)
        {
            if (hold != _hold)
            {
                return false;
            }

            _isHeld = false;
            return TryStart();
        }
    }

    /// <summary>The loop ended.</summary>
    /// <returns>True when the caller must start it again.</returns>
    public bool Finish()
    {
        lock (_gate)
        {
            _isRunning = false;
            return TryStart();
        }
    }

    private bool TryStart()
    {
        if (_isRunning || IsStopped || _pending == RepoChangeKind.None)
        {
            return false;
        }

        _isRunning = true;
        return true;
    }
}
