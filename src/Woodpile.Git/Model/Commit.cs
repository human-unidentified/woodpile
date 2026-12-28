using Woodpile.Platform.Text;

namespace Woodpile.Git.Model;

public sealed record Commit(
    string Sha,
    IReadOnlyList<string> Parents,
    string AuthorName,
    string AuthorEmail,
    DateTimeOffset AuthorDate,
    string Subject)
{
    public string ShortSha => ShaText.ShortSha(Sha);
}
