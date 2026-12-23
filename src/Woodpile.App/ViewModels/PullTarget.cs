namespace Woodpile.App.ViewModels;

public static class PullTarget
{
    /// <returns>The upstream or the branch with the same name. Null when the remote has neither, then the user must choose.</returns>
    public static string? DefaultBranch(IReadOnlyList<string> remoteBranches, string remote, string upstream, string localBranch)
    {
        var upstreamBranch = upstream.StartsWith(remote + "/", StringComparison.Ordinal) ? upstream[(remote.Length + 1)..] : null;
        return remoteBranches.FirstOrDefault(branch => branch == upstreamBranch)
            ?? remoteBranches.FirstOrDefault(branch => branch == localBranch);
    }
}
