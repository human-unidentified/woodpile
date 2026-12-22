namespace Woodpile.Git.Model;

/// <summary>A commit message that git holds. Text is decoded as UTF-8.</summary>
/// <param name="GitKeepsBytes">True when a commit that reuses the message writes the same bytes.</param>
public sealed record StoredMessage(string Text, bool GitKeepsBytes)
{
    public bool IsDamaged => Text.Contains('\uFFFD');
}
