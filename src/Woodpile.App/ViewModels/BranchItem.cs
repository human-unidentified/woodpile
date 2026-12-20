using Avalonia;

namespace Woodpile.App.ViewModels;

public sealed record BranchItem(
    string Name,
    bool IsCurrent,
    string? DisplayLabel = null,
    string? WorktreePath = null,
    string? WorktreeTooltip = null,
    string Sha = "",
    int Depth = 0,
    bool IsSelected = false,
    string? Upstream = null,
    int Ahead = 0,
    int Behind = 0,
    string FullPath = "",
    bool IsExpanded = true)
{
    public string Label => (DisplayLabel ?? Name).TrimStart();

    public bool IsGroup => string.IsNullOrEmpty(Name);

    public bool IsInWorktree => !string.IsNullOrEmpty(WorktreePath);

    public bool HasUpstreamDelta => Ahead > 0 || Behind > 0;

    public string UpstreamDeltaText
    {
        get
        {
            var parts = new List<string>(2);
            if (Ahead > 0)
            {
                parts.Add($"↑{Ahead}");
            }

            if (Behind > 0)
            {
                parts.Add($"↓{Behind}");
            }

            return string.Join(' ', parts);
        }
    }

    public Thickness IndentMargin => new(Depth * 12, 0, 0, 0);
}
