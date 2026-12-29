namespace Woodpile.Git.Model;

public sealed record HistoryScope(bool All, IReadOnlyList<string> Revisions)
{
    public static HistoryScope AllBranches { get; } = new(true, []);

    /// <summary>Adds a revision that is not reachable from a ref, such as a commit pinned before a ref moved.</summary>
    public HistoryScope WithRevision(string revision) => new(All, [.. Revisions, revision]);

    public static HistoryScope ForCurrentBranch(IReadOnlyList<RefInfo> refs, HeadInfo? head)
    {
        var revisions = new List<string> { "HEAD" };
        var currentRef = refs.FirstOrDefault(reference =>
            reference.Kind == RefKind.LocalBranch
            && (reference.IsCurrent
                || (head is { IsDetached: false }
                    && string.Equals(reference.Name, head.Branch, StringComparison.Ordinal))));
        if (currentRef is not null)
        {
            // The upstream stays in the config after a prune deletes it, and "git log" fails for a missing ref.
            if (FindUpstream(refs, currentRef) is { } upstream)
            {
                revisions.Add(FullName(upstream));
            }
        }

        return new(false, revisions);
    }

    /// <returns>Null when the branch has no upstream or the upstream was deleted.</returns>
    public static RefInfo? FindUpstream(IReadOnlyList<RefInfo> refs, RefInfo branch)
    {
        var upstreamRef = branch.UpstreamRef is { Length: > 0 } fullName ? fullName : $"refs/remotes/{branch.Upstream}";
        return Find(StringComparison.Ordinal)
            // The config can have "Feature/x" when the folder on the disk is "feature".
            ?? (OperatingSystem.IsWindows() ? Find(StringComparison.OrdinalIgnoreCase) : null);

        RefInfo? Find(StringComparison comparison) =>
            refs.FirstOrDefault(reference => string.Equals(FullName(reference), upstreamRef, comparison));
    }

    private static string FullName(RefInfo reference) => reference.Kind switch
    {
        RefKind.LocalBranch => $"refs/heads/{reference.Name}",
        RefKind.RemoteBranch => $"refs/remotes/{reference.Name}",
        _ => $"refs/tags/{reference.Name}",
    };
}
