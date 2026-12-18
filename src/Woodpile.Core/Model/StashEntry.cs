namespace Woodpile.Core.Model;

public sealed record StashEntry(
    string RefName,
    string Message,
    DateTimeOffset CreatedAt)
{
    public string Display => $"{RefName}: {Message}";
}
