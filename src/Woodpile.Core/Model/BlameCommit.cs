namespace Woodpile.Core.Model;

public sealed record BlameCommit(
    string Sha,
    string AuthorName,
    string AuthorMail,
    DateTimeOffset AuthorTime,
    string Summary,
    bool IsBoundary,
    string? PreviousSha,
    string? PreviousPath,
    string Path)
{
    private const char ZeroDigit = '0';

    public bool IsUncommitted => Sha.Length > 0 && Sha.AsSpan().IndexOfAnyExcept(ZeroDigit) < 0;

    public string ShortSha => Sha.Length > 8 ? Sha[..8] : Sha;
}
