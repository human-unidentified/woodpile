using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>The remote and the remote branch that the Push dialog starts with.</summary>
internal sealed record PushDefaults(string Remote, string RemoteBranch)
{
    /// <param name="remotes">The configured remotes, at least one.</param>
    /// <param name="selectedRemote">The remote that the user chose in a menu. Blank for no choice.</param>
    /// <param name="resolvedRemote">The remote that git resolves. It is used only with no choice.</param>
    public static PushDefaults Resolve(
        IReadOnlyList<string> remotes,
        string? selectedRemote,
        string? resolvedRemote,
        string localBranch,
        string currentBranch,
        string upstream)
    {
        var remote = string.IsNullOrWhiteSpace(selectedRemote)
            ? resolvedRemote ?? remotes[0]
            : remotes.Contains(selectedRemote) ? selectedRemote : remotes[0];
        var remoteBranch = localBranch == currentBranch
            ? RemoteBranchName.Split(remotes, upstream)?.Branch ?? localBranch
            : localBranch;
        return new PushDefaults(remote, remoteBranch);
    }
}
