using System.ComponentModel;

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
    int Behind = 0,
    bool IsWorktreeMissing = false) : ITreeRow, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public SelectedCommitMark CommitMark { get; init; } = new();

    public string Key => "leaf:" + Name;

    public string Label => (DisplayLabel ?? Name).TrimStart();

    public bool IsInWorktree => !string.IsNullOrEmpty(WorktreePath);

    public BranchWorktree? Worktree => IsInWorktree ? new(WorktreePath!, IsWorktreeMissing) : null;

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

    public string Tooltip => SidebarHints.BranchTooltip(this);

    public string AccessibleName => SidebarHints.BranchAccessibleName(this);

    public void NotifyCommitMarkChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tooltip)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AccessibleName)));
    }

    public bool Equals(BranchItem? other) =>
        other is not null
        && string.Equals(Name, other.Name, StringComparison.Ordinal)
        && IsCurrent == other.IsCurrent
        && string.Equals(DisplayLabel, other.DisplayLabel, StringComparison.Ordinal)
        && string.Equals(WorktreePath, other.WorktreePath, StringComparison.Ordinal)
        && string.Equals(WorktreeTooltip, other.WorktreeTooltip, StringComparison.Ordinal)
        && string.Equals(Sha, other.Sha, StringComparison.Ordinal)
        && Depth == other.Depth
        && string.Equals(Upstream, other.Upstream, StringComparison.Ordinal)
        && Ahead == other.Ahead
        && Behind == other.Behind
        && IsWorktreeMissing == other.IsWorktreeMissing;

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Name, StringComparer.Ordinal);
        hash.Add(IsCurrent);
        hash.Add(DisplayLabel, StringComparer.Ordinal);
        hash.Add(WorktreePath, StringComparer.Ordinal);
        hash.Add(WorktreeTooltip, StringComparer.Ordinal);
        hash.Add(Sha, StringComparer.Ordinal);
        hash.Add(Depth);
        hash.Add(Upstream, StringComparer.Ordinal);
        hash.Add(Ahead);
        hash.Add(Behind);
        hash.Add(IsWorktreeMissing);
        return hash.ToHashCode();
    }

    public override string ToString() => Name;
}
