namespace Woodpile.App.ViewModels;

public sealed record BranchItem(
    string Name,
    bool IsCurrent,
    string? DisplayLabel = null,
    string? WorktreePath = null,
    string? WorktreeTooltip = null,
    string Sha = "",
    int Depth = 0,
    string? Upstream = null,
    int Ahead = 0,
    int Behind = 0) : ITreeRow
{
    public SelectedCommitMark CommitMark { get; init; } = new();

    public string Key => "leaf:" + Name;

    public string Label => (DisplayLabel ?? Name).TrimStart();

    public bool IsInWorktree => !string.IsNullOrEmpty(WorktreePath);

    public bool HasAhead => Ahead > 0;

    public bool HasBehind => Behind > 0;

    public bool HasUpstreamDelta => Ahead > 0 || Behind > 0;

    public string UpstreamDeltaTooltip
    {
        get
        {
            var parts = new List<string>(2);
            if (Ahead > 0)
            {
                parts.Add($"{Ahead} to push");
            }

            if (Behind > 0)
            {
                parts.Add($"{Behind} to pull");
            }

            return string.Join(", ", parts);
        }
    }

    public override string ToString() => Name;
}
