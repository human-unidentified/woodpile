using Woodpile.Platform.Text;

namespace Woodpile.Git.Model;

/// <param name="IsPublished">A branch of a remote already has the commit.</param>
public sealed record RebaseCommit(
    string Sha,
    IReadOnlyList<string> Parents,
    string Author,
    DateTimeOffset AuthorDate,
    string Message,
    bool IsPublished = false)
{
    public string ShortSha => ShaText.ShortSha(Sha);

    public string Subject => Message.Split('\n')[0].TrimEnd('\r');
}
