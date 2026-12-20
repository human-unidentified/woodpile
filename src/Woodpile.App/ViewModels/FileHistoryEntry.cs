namespace Woodpile.App.ViewModels;

public sealed record FileHistoryEntry(
    string Sha,
    string ShortSha,
    string Subject,
    string Author,
    string DateText,
    DateTimeOffset Date,
    string Path)
{
    public string Label => $"{ShortSha}  {Subject}";

    public string Meta => $"{Author}  ·  {DateText}";
}
