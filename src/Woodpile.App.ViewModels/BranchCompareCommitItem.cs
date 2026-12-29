namespace Woodpile.App.ViewModels;

/// <summary>A commit that is only on one side of a branch comparison, or its equivalent on the other side.</summary>
public sealed record BranchCompareCommitItem(
    string Sha,
    string ShortSha,
    string Subject,
    string Author,
    string Date,
    bool IsEquivalent)
{
    public string MetaLine => $"{Author} \u00b7 {Date}";

    public string EquivalentTooltip => "This commit has an equivalent commit on the other side.";

    public string Tooltip => IsEquivalent
        ? $"{Subject}{Environment.NewLine}{Author}, {Date} \u00b7 {ShortSha}{Environment.NewLine}{EquivalentTooltip}"
        : $"{Subject}{Environment.NewLine}{Author}, {Date} \u00b7 {ShortSha}";

    public string AccessibleName => IsEquivalent
        ? $"{Subject}, {Author}, {Date}, {ShortSha}, equivalent commit"
        : $"{Subject}, {Author}, {Date}, {ShortSha}";

    public override string ToString() => AccessibleName;
}
