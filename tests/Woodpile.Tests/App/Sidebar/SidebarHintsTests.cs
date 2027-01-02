using System.Globalization;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class SidebarHintsTests
{
    [Theory]
    [InlineData(0, "0 changes")]
    [InlineData(1, "1 change")]
    [InlineData(7, "7 changes")]
    public void ChangesCount_UsesTheRightPlural(int count, string expected) =>
        Assert.Equal(expected, SidebarHints.ChangesCount(count));

    [Theory]
    [InlineData(0, "0 changes")]
    [InlineData(1, "1 change")]
    [InlineData(3, "3 changes")]
    public void WorkingCopyTooltips_NameTheActionShortcutAndCount(int count, string countText)
    {
        var changes = SidebarHints.ChangesTooltip(count);
        Assert.Equal(
            $"Show the changed files and write a commit. Shortcut: {SidebarHints.Modifier}+Shift+G. {countText}",
            changes);
        Assert.Equal($"Changes, {countText}", SidebarHints.ChangesAccessibleName(count));
    }

    [Fact]
    public void HistoryTooltips_NameTheActionShortcutAndCountWhenAvailable()
    {
        Assert.Equal(
            $"Show the commit history. Shortcut: {SidebarHints.Modifier}+Shift+H",
            SidebarHints.HistoryTooltip(null));
        Assert.Equal("History", SidebarHints.HistoryAccessibleName(null));
        Assert.Equal(
            $"Show the commit history. Shortcut: {SidebarHints.Modifier}+Shift+H. 12 commits",
            SidebarHints.HistoryTooltip("12 commits"));
        Assert.Equal("History, 12 commits", SidebarHints.HistoryAccessibleName("12 commits"));
    }

    [Theory]
    [InlineData("LOCAL BRANCHES", "0", true, "Collapse LOCAL BRANCHES (0)")]
    [InlineData("LOCAL BRANCHES", "1", false, "Expand LOCAL BRANCHES (1)")]
    [InlineData("LOCAL BRANCHES", "12", true, "Collapse LOCAL BRANCHES (12)")]
    [InlineData("WORKING COPY", null, true, "Collapse WORKING COPY")]
    [InlineData("TAGS", "", false, "Expand TAGS")]
    public void SectionHeaderHint_SaysTheActionTitleAndCount(
        string title,
        string? count,
        bool isExpanded,
        string expected)
    {
        Assert.Equal(expected, SidebarHints.SectionHeaderHint(title, count, isExpanded));
    }

    [Fact]
    public void WorktreeTooltip_ShowsAllAvailableDetails()
    {
        var item = new WorktreeItem(@"C:\repo\.worktrees\feature", isMain: false, "feature")
        {
            BranchText = "feature/login",
            Task = "Fix the login form",
            ChangesCount = 1,
            ChangesText = "1 change",
            IsActive = true,
            ActivityText = "active · <1 min ago",
            IsLocked = true,
        };

        Assert.Equal(
            "feature\nfeature/login · Fix the login form\nPath: C:\\repo\\.worktrees\\feature\n1 change\nactive · <1 min ago\nLocked",
            item.Tooltip);
        Assert.Equal(
            "feature, feature/login · Fix the login form, 1 change, active · <1 min ago, Locked",
            item.AccessibleName);
    }

    [Theory]
    [InlineData("0 changes")]
    [InlineData("1 change")]
    [InlineData("9 changes")]
    public void WorktreeTooltip_ShowsTheChangesText(string changesText)
    {
        var item = new WorktreeItem(@"C:\repo\wt", isMain: false, "wt")
        {
            BranchText = "main",
            ChangesText = changesText,
        };

        Assert.Contains(changesText, item.Tooltip, StringComparison.Ordinal);
        Assert.Contains(changesText, item.AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public void WorktreeTooltip_WithIdleActivity_ShowsIdle()
    {
        var item = new WorktreeItem(@"C:\repo\wt", isMain: false, "wt")
        {
            BranchText = "main",
            IsActive = false,
            ActivityText = "idle · 12 min",
        };

        Assert.Contains("idle · 12 min", item.Tooltip, StringComparison.Ordinal);
        Assert.Contains("idle · 12 min", item.AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public void WorktreeTooltip_WithoutActivity_DoesNotInventIdle()
    {
        var item = new WorktreeItem(@"C:\repo\wt", isMain: false, "wt")
        {
            BranchText = "main",
            IsActive = false,
            ActivityText = string.Empty,
        };

        Assert.Equal("wt\nmain\nPath: C:\\repo\\wt\n0 changes", item.Tooltip);
        Assert.DoesNotContain("idle", item.Tooltip, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("idle", item.AccessibleName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WorktreeTooltip_ShowsLockedMissingAndTheFullLongPath()
    {
        var path = Path.Combine(
            "C:\\",
            new string('a', 120),
            "a-very-long-worktree-folder-name-that-must-not-be-cut");
        var item = new WorktreeItem(path, isMain: false, "long")
        {
            BranchText = "feature",
            ChangesText = "2 changes",
            IsPrunable = true,
            IsLocked = true,
        };

        Assert.Contains($"Path: {path}", item.Tooltip, StringComparison.Ordinal);
        Assert.Contains("Locked", item.Tooltip, StringComparison.Ordinal);
        Assert.Contains("Folder is missing", item.Tooltip, StringComparison.Ordinal);
        Assert.Contains("Locked", item.AccessibleName, StringComparison.Ordinal);
        Assert.Contains("Folder is missing", item.AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public void BranchTooltip_ShowsCurrentNameAndSelectedCommit()
    {
        var item = new BranchItem("feature/long-name", IsCurrent: true, DisplayLabel: "long-name")
        {
            CommitMark = new SelectedCommitMark(true),
        };

        Assert.Equal(
            "feature/long-name\nCurrent branch\nNo upstream branch\nAt the selected commit",
            item.Tooltip);
        Assert.Equal(
            "feature/long-name, Current branch, No upstream branch, At the selected commit",
            item.AccessibleName);
    }

    [Theory]
    [InlineData(1, 0, "1 commit to push")]
    [InlineData(0, 1, "1 commit to pull")]
    [InlineData(2, 1, "2 commits to push, 1 commit to pull")]
    public void BranchTooltip_ShowsUpstreamAndDelta(int ahead, int behind, string delta)
    {
        var item = new BranchItem("feature/x", IsCurrent: false, Upstream: "origin/feature/x", Ahead: ahead, Behind: behind);

        Assert.Contains("Upstream: origin/feature/x", item.Tooltip, StringComparison.Ordinal);
        Assert.Contains(delta, item.Tooltip, StringComparison.Ordinal);
        Assert.Contains(delta, item.AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public void BranchTooltip_ShowsTheWorktreePath()
    {
        var item = new BranchItem(
            "feature/x",
            IsCurrent: false,
            WorktreePath: "/repo/.worktrees/feature-x",
            WorktreeTooltip: "Checked out in worktree: /repo/.worktrees/feature-x");

        Assert.Contains(
            "Checked out in worktree: /repo/.worktrees/feature-x",
            item.Tooltip,
            StringComparison.Ordinal);
        Assert.Contains(
            "Checked out in worktree: /repo/.worktrees/feature-x",
            item.AccessibleName,
            StringComparison.Ordinal);
    }

    [Fact]
    public void FolderTexts_ShowTheFullPathAndTheCurrentBranchHint()
    {
        var folder = new SidebarFolderRow(
            SidebarFolderKey.Parse("heads/feature/x"), "x", depth: 1, isExpanded: false, containsCurrent: true);

        Assert.Equal("feature/x", folder.Tooltip);
        Assert.Equal("feature/x, contains current branch", folder.AccessibleName);

        folder.ContainsCurrent = false;

        Assert.Equal("feature/x", folder.AccessibleName);
    }

    [Fact]
    public void RemoteBranchAndTagTexts_NameTheirTypeFullNameAndShortSha()
    {
        var remote = new SidebarRefItem("main", "0123456789abcdef", "origin/main", Kind: SidebarRefKind.RemoteBranch);
        var tag = new SidebarRefItem("v1.2.3", "abcdef0123456789", "v1.2.3", Kind: SidebarRefKind.Tag);

        Assert.Equal("Remote branch: origin/main\nCommit: 0123456", remote.Tooltip);
        Assert.Equal("Remote branch origin/main, commit 0123456", remote.AccessibleName);
        Assert.DoesNotContain("Tag", remote.Tooltip, StringComparison.Ordinal);

        Assert.Equal("Tag: v1.2.3\nCommit: abcdef0", tag.Tooltip);
        Assert.Equal("Tag v1.2.3, commit abcdef0", tag.AccessibleName);
        Assert.DoesNotContain("Remote branch", tag.Tooltip, StringComparison.Ordinal);
    }

    [Fact]
    public void StashTexts_ShowRefFullLongMessageDateAndShortSha()
    {
        var message = "A long stash message that keeps every word so the tooltip is not limited to the short row label";
        var entry = new StashEntry(
            "stash@{0}",
            message,
            new DateTimeOffset(2026, 12, 28, 10, 30, 0, TimeSpan.Zero),
            "0123456789abcdef");
        var item = new StashItem(entry);
        var date = entry.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        Assert.Equal($"stash@{{0}}\n{message}\nDate: {date}\nCommit: 0123456", item.Tooltip);
        Assert.Equal($"stash@{{0}}, {message}, date {date}, commit 0123456", item.AccessibleName);
    }

    [Fact]
    public void SubmoduleTexts_ShowPathStateAndAction()
    {
        var clean = new SubmoduleItem("libs/child", "0123456789abcdef", SubmoduleState.Ok);
        var changed = new SubmoduleItem("libs/child", "0123456789abcdef", SubmoduleState.Modified);
        var uninitialized = new SubmoduleItem("libs/child", "0123456789abcdef", SubmoduleState.Uninitialized);

        Assert.Equal("libs/child\nCommit: 0123456\nDouble-click to open the submodule.", clean.Tooltip);
        Assert.Equal("libs/child, commit 0123456, Double-click to open the submodule.", clean.AccessibleName);
        Assert.Equal("libs/child\nPointer changed\nDouble-click to open the submodule.", changed.Tooltip);
        Assert.Equal("libs/child, pointer changed, Double-click to open the submodule.", changed.AccessibleName);
        Assert.Equal("libs/child\nUninitialized\nDouble-click to initialize the submodule.", uninitialized.Tooltip);
        Assert.Equal("libs/child, uninitialized, Double-click to initialize the submodule.", uninitialized.AccessibleName);
    }

    [Fact]
    public void NewWorktreeTooltip_NamesTheGitCommand() =>
        Assert.Equal("Create a new worktree in a separate folder (git worktree add)", SidebarHints.NewWorktreeTooltip);
}
