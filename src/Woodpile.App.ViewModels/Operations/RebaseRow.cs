using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>One line of the rebase plan: a commit, or several commits that become one.</summary>
/// <param name="Commits">In the order in which git applies them: the oldest first.</param>
/// <param name="NewMessage">Null keeps the message of the commit. A group always has one.</param>
public sealed record RebaseRow(IReadOnlyList<RebaseCommit> Commits, string? NewMessage = null, bool IsDeleted = false)
{
    public bool IsGroup => Commits.Count > 1;

    public string Message => NewMessage ?? Commits[0].Message;

    public string Subject => Message.Split('\n')[0].TrimEnd('\r');
}
