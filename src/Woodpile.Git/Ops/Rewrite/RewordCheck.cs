using System.Text;
using Woodpile.Git.Model;

namespace Woodpile.Git.Ops;

/// <summary>What Reword knows about a commit before the user writes the new message.</summary>
public sealed record RewordCheck(StoredMessage Message, string? HistoryReason, string? NonAsciiReason)
{
    /// <returns>Why <paramref name="text"/> must not be written, or null.</returns>
    public string? BlockedReason(string text) =>
        HistoryReason
        ?? CommitMessageRules.BlockedReason(Message, text)
        ?? (Ascii.IsValid(text) ? null : NonAsciiReason);
}
