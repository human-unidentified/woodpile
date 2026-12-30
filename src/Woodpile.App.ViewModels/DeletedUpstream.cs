using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>Git keeps the upstream name in the config when the upstream branch does not exist.</summary>
public static class DeletedUpstream
{
    /// <param name="upstream">The name from "git status".</param>
    public static bool Is(IReadOnlyList<RefInfo> refs, string? branch, string upstream) =>
        branch is not null
        && upstream.Length > 0
        && refs.FirstOrDefault(reference => reference.Kind == RefKind.LocalBranch && reference.Name == branch) is { UpstreamRef: { } upstreamRef } current
        // The upstream in the config can change after the refs were read. Then the answer is not known.
        && upstreamRef.EndsWith("/" + upstream, StringComparison.Ordinal)
        && HistoryScope.FindUpstream(refs, current) is null
        && (upstreamRef.StartsWith("refs/heads/", StringComparison.Ordinal) || HasBranchOfSameRemote(refs, upstreamRef, current.UpstreamRemoteRef));

    // Without any branch of the remote, the remote is empty or was never fetched. A clone of an empty remote has this state.
    private static bool HasBranchOfSameRemote(IReadOnlyList<RefInfo> refs, string upstreamRef, string? remoteRef)
    {
        var branch = remoteRef?.Replace("refs/heads/", string.Empty, StringComparison.Ordinal);
        if (string.IsNullOrEmpty(branch) || !upstreamRef.EndsWith("/" + branch, StringComparison.Ordinal))
        {
            return false;
        }

        var folder = upstreamRef[..^branch.Length];
        return refs.Any(reference => reference.Kind == RefKind.RemoteBranch
            && $"refs/remotes/{reference.Name}".StartsWith(folder, StringComparison.Ordinal));
    }
}
