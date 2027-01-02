namespace Woodpile.App.ViewModels;

public sealed record FileHistoryEntry(
    string Sha,
    string ShortSha,
    string Subject,
    string Author,
    string DateText,
    DateTimeOffset Date,
    string Path,
    string? OldPath = null)
{
    public string Label => $"{ShortSha}  {Subject}";

    public string Meta => $"{Author}  ·  {DateText}";

    public bool IsRenamed =>
        !string.IsNullOrEmpty(OldPath) && !string.Equals(OldPath, Path, StringComparison.Ordinal);

    public string PathDisplay =>
        IsRenamed
            ? $"{DisplayText.EscapeForDisplay(OldPath!)} \u2192 {DisplayText.EscapeForDisplay(Path)}"
            : DisplayText.EscapeForDisplay(Path);

    public string PathToolTip => PathDisplay;
}
