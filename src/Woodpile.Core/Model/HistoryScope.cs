namespace Woodpile.Core.Model;

public sealed record HistoryScope(bool All, IReadOnlyList<string> Revisions)
{
    public static HistoryScope AllBranches { get; } = new(true, []);

    public static HistoryScope ForRevisions(params string[] revisions) => new(false, revisions);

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
            if (currentRef.UpstreamRef is { Length: > 0 } upstreamRef)
            {
                revisions.Add(upstreamRef);
            }
            else if (currentRef.Upstream is { Length: > 0 } upstream)
            {
                revisions.Add($"refs/remotes/{upstream}");
            }
        }

        return new(false, revisions);
    }
}
