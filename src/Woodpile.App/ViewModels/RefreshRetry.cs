using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

/// <summary>Gives a failed part of a background refresh one more run, then one message until the part works again.</summary>
public sealed class RefreshRetry
{
    private RepoChangeKind _failed;
    private RepoChangeKind _reported;

    /// <summary>The parts that failed in their last run.</summary>
    public RepoChangeKind Failed => _failed;

    /// <returns>The parts to run again, and true when a part failed in its second run.</returns>
    public (RepoChangeKind Again, bool Report) After(RepoChangeKind ran, RepoChangeKind failed)
    {
        var again = failed & ~_failed;
        var lost = failed & _failed & ~_reported;
        _failed = (_failed & ~ran) | failed;
        _reported = (_reported & ~(ran & ~failed)) | lost;
        return (again, lost != RepoChangeKind.None);
    }
}
