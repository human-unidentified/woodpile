using Woodpile.Platform.Text;

namespace Woodpile.Git.Model;

/// <summary>A commit that no branch, tag, stash or backup keeps.</summary>
/// <param name="Source">The newest reflog entry of the commit, for example "main: commit: Add a file", or null.</param>
public sealed record LostCommit(
    string Sha,
    DateTimeOffset CreatedAt,
    string Subject,
    int ParentCount,
    bool IsStash,
    string? Source)
{
    public string ShortSha => ShaText.ShortSha(Sha);
}
