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

    // A group always has a message, so only a text that differs from the joined originals is new.
    public bool HasNewMessage => NewMessage is not null && (!IsGroup || HasTextOtherThan(Commits.Select(commit => commit.Message)));

    public bool HasTextOtherThan(IEnumerable<string> messages) => Message.ReplaceLineEndings("\n").TrimEnd() != Join(messages);

    public static string Join(IEnumerable<string> messages) =>
        string.Join("\n\n", messages.Select(message => message.ReplaceLineEndings("\n").TrimEnd()).Where(message => message.Length > 0));
}
