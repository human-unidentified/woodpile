namespace Woodpile.Git.Model;

/// <param name="IsDamaged">The message is not valid UTF-8, so <paramref name="Text"/> has lost some of its bytes.</param>
/// <param name="HasOwnEncoding">i18n.commitEncoding is set and is not UTF-8. It is read only for a damaged message.</param>
/// <param name="Commit">The short SHA of the commit that holds the message, or null for a prepared message.</param>
/// <param name="IsCopy">The message goes into a new commit, so git has nothing to reuse.</param>
public sealed record StoredMessage(
    string Text,
    bool IsDamaged = false,
    bool HasOwnEncoding = false,
    string? Commit = null,
    bool IsCopy = false)
{
    public bool GitKeepsBytes => HasOwnEncoding && !IsCopy;
}
