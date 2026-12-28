using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

/// <summary>Tooltip and screen reader texts of sidebar rows and section headers.</summary>
public static class SidebarHints
{
    public static string Modifier => OperatingSystem.IsMacOS() ? "Cmd" : "Ctrl";

    public const string NewWorktreeTooltip = "Create a new worktree in a separate folder (git worktree add)";

    public static string ChangesTooltip(int changes) =>
        $"Show the changed files and write a commit. Shortcut: {Modifier}+Shift+G. {ChangesCount(changes)}";

    public static string ChangesAccessibleName(int changes) => $"Changes, {ChangesCount(changes)}";

    public static string HistoryTooltip(string? countText) =>
        $"Show the commit history. Shortcut: {Modifier}+Shift+H"
        + (string.IsNullOrEmpty(countText) ? string.Empty : $". {countText}");

    public static string HistoryAccessibleName(string? countText) =>
        string.IsNullOrEmpty(countText) ? "History" : $"History, {countText}";

    public static string SectionHeaderHint(string title, string? count, bool isExpanded)
    {
        var action = isExpanded ? "Collapse" : "Expand";
        return string.IsNullOrWhiteSpace(count) ? $"{action} {title}" : $"{action} {title} ({count})";
    }

    public static string ChangesCount(int count) => count switch
    {
        0 => "0 changes",
        1 => "1 change",
        _ => $"{count} changes",
    };

    public static string WorktreeTooltip(WorktreeItem item)
    {
        var lines = new List<string>();
        if (!string.IsNullOrEmpty(item.Name))
        {
            lines.Add(item.Name);
        }

        if (!string.IsNullOrEmpty(item.Subtitle))
        {
            lines.Add(item.Subtitle);
        }

        lines.Add($"Path: {item.Path}");
        if (!string.IsNullOrEmpty(item.ChangesText))
        {
            lines.Add(item.ChangesText);
        }

        if (!string.IsNullOrEmpty(item.ActivityText))
        {
            lines.Add(item.ActivityText);
        }

        if (item.IsLocked)
        {
            lines.Add("Locked");
        }

        if (item.IsPrunable)
        {
            lines.Add("Folder is missing");
        }

        return string.Join('\n', lines);
    }

    public static string WorktreeAccessibleName(WorktreeItem item)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(item.Name))
        {
            parts.Add(item.Name);
        }

        if (!string.IsNullOrEmpty(item.Subtitle))
        {
            parts.Add(item.Subtitle);
        }

        if (!string.IsNullOrEmpty(item.ChangesText))
        {
            parts.Add(item.ChangesText);
        }

        if (!string.IsNullOrEmpty(item.ActivityText))
        {
            parts.Add(item.ActivityText);
        }

        if (item.IsLocked)
        {
            parts.Add("Locked");
        }

        if (item.IsPrunable)
        {
            parts.Add("Folder is missing");
        }

        return string.Join(", ", parts);
    }

    public static string BranchTooltip(BranchItem item) => string.Join('\n', BranchParts(item));

    public static string BranchAccessibleName(BranchItem item) => string.Join(", ", BranchParts(item));

    public static string RefTooltip(SidebarRefKind kind, string name, string sha)
    {
        var lines = RefLines(kind, name, sha);
        return string.Join('\n', lines);
    }

    public static string RefAccessibleName(SidebarRefKind kind, string name, string sha)
    {
        var type = kind == SidebarRefKind.Tag ? "Tag" : "Remote branch";
        var parts = new List<string> { $"{type} {name}" };
        var shortSha = ShaText.ShortSha(sha);
        if (shortSha.Length > 0)
        {
            parts.Add($"commit {shortSha}");
        }

        return string.Join(", ", parts);
    }

    public static string StashTooltip(StashItem item)
    {
        var lines = new List<string> { item.RefName };
        if (!string.IsNullOrEmpty(item.Message))
        {
            lines.Add(item.Message);
        }

        lines.Add($"Date: {StashDate(item)}");
        if (item.ShortSha.Length > 0)
        {
            lines.Add($"Commit: {item.ShortSha}");
        }

        return string.Join('\n', lines);
    }

    public static string StashAccessibleName(StashItem item)
    {
        var parts = new List<string> { item.RefName };
        if (!string.IsNullOrEmpty(item.Message))
        {
            parts.Add(item.Message);
        }

        parts.Add($"date {StashDate(item)}");
        if (item.ShortSha.Length > 0)
        {
            parts.Add($"commit {item.ShortSha}");
        }

        return string.Join(", ", parts);
    }

    public static string SubmoduleTooltip(SubmoduleItem item) =>
        string.Join('\n', [item.Path, SubmoduleStateText(item, colon: true), SubmoduleAction(item)]);

    public static string SubmoduleAccessibleName(SubmoduleItem item) =>
        string.Join(", ", [item.Path, SubmoduleStateText(item, colon: false), SubmoduleAction(item)]);

    private static List<string> BranchParts(BranchItem item)
    {
        var parts = new List<string> { item.Name };
        if (item.IsCurrent)
        {
            parts.Add("Current branch");
        }

        parts.Add(string.IsNullOrEmpty(item.Upstream) ? "No upstream branch" : $"Upstream: {item.Upstream}");
        var delta = BranchDelta(item.Ahead, item.Behind);
        if (delta.Length > 0)
        {
            parts.Add(delta);
        }

        if (item.IsInWorktree)
        {
            parts.Add(string.IsNullOrEmpty(item.WorktreeTooltip)
                ? $"Checked out in worktree: {item.WorktreePath}"
                : item.WorktreeTooltip);
        }

        if (item.CommitMark.IsAtSelectedCommit)
        {
            parts.Add("At the selected commit");
        }

        return parts;
    }

    private static string BranchDelta(int ahead, int behind)
    {
        var parts = new List<string>(2);
        if (ahead > 0)
        {
            parts.Add($"{Commits(ahead)} to push");
        }

        if (behind > 0)
        {
            parts.Add($"{Commits(behind)} to pull");
        }

        return string.Join(", ", parts);
    }

    private static string Commits(int count) => count == 1 ? "1 commit" : $"{count} commits";

    private static List<string> RefLines(SidebarRefKind kind, string name, string sha)
    {
        var type = kind == SidebarRefKind.Tag ? "Tag" : "Remote branch";
        var lines = new List<string> { $"{type}: {name}" };
        var shortSha = ShaText.ShortSha(sha);
        if (shortSha.Length > 0)
        {
            lines.Add($"Commit: {shortSha}");
        }

        return lines;
    }

    private static string StashDate(StashItem item) =>
        item.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string SubmoduleStateText(SubmoduleItem item, bool colon)
    {
        if (item.State == SubmoduleState.Ok)
        {
            if (item.ShortSha.Length == 0)
            {
                return "Clean";
            }

            return colon ? $"Commit: {item.ShortSha}" : $"commit {item.ShortSha}";
        }

        if (item.State == SubmoduleState.Uninitialized)
        {
            return colon ? "Uninitialized" : "uninitialized";
        }

        return colon ? "Pointer changed" : "pointer changed";
    }

    private static string SubmoduleAction(SubmoduleItem item) =>
        item.IsUninitialized ? "Double-click to initialize the submodule." : "Double-click to open the submodule.";
}
