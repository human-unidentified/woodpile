using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

/// <summary>Collects the changes of a repository for one refresh loop. While paused, it keeps them and starts no loop.</summary>
public sealed class RefreshQueue
{
    private readonly object _gate = new();
    private RepoChangeKind _pending;
    private bool _isRunning;
    private bool _isPaused;

    /// <returns>True when the caller must start the loop.</returns>
    public bool Add(RepoChangeKind kind)
    {
        lock (_gate)
        {
            _pending |= kind;
            return TryStart();
        }
    }

    /// <returns>True when the caller must start the loop.</returns>
    public bool SetPaused(bool paused)
    {
        lock (_gate)
        {
            _isPaused = paused;
            return TryStart();
        }
    }

    /// <returns>None when the loop must end.</returns>
    public RepoChangeKind Take()
    {
        lock (_gate)
        {
            if (_isPaused)
            {
                return RepoChangeKind.None;
            }

            var kind = _pending;
            _pending = RepoChangeKind.None;
            return kind;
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
        if (_isRunning || _isPaused || _pending == RepoChangeKind.None)
        {
            return false;
        }

        _isRunning = true;
        return true;
    }
}
