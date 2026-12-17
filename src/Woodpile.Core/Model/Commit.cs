namespace Woodpile.Core.Model;

public sealed record Commit(
    string Sha,
    IReadOnlyList<string> Parents,
    string AuthorName,
    string AuthorEmail,
    DateTimeOffset AuthorDate,
    string Subject)
{
    public string ShortSha => Sha.Length > 8 ? Sha[..8] : Sha;
}
