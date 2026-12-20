namespace Woodpile.Core.Model;

public sealed record StashEntry(
    string RefName,
    string Message,
    DateTimeOffset CreatedAt,
    string Sha)
{
    public string Display => $"{RefName}: {Message}";
}
