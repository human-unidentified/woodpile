using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SidebarHintsWindowTests(HeadlessApp app)
{
    private const string StashMessage = "A long stash message that stays complete in the tooltip";

    [Fact]
    public async Task SidebarRows_ShowFullTooltipsAndAccessibleNames()
    {
        using var child = HistoryRepo.Create(1);
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Branch("feature/demo");
        repo.Run("tag", "v1.0");
        repo.Run("update-ref", "refs/remotes/origin/main", head);
        repo.Run("submodule", "--quiet", "add", child.RepoPath, "libs/child");
        repo.Commit("Add submodule");
        repo.WriteFile("file.txt", "stashed");
        repo.Run("stash", "push", "--include-untracked", "-m", StashMessage);
        repo.Run("worktree", "add", "--quiet", "-b", "linked", Path.Combine(repo.RepoPath, ".git", "linked"));

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            driver.ViewModel.SidebarWorkingCopyExpanded = true;
            driver.ViewModel.SidebarBranchesExpanded = true;
            driver.ViewModel.SidebarWorktreesExpanded = true;
            driver.ViewModel.SidebarRemotesExpanded = true;
            driver.ViewModel.SidebarTagsExpanded = true;
            driver.ViewModel.SidebarStashExpanded = true;
            driver.ViewModel.SidebarSubmodulesExpanded = true;
            await driver.WaitForAsync(
                () => tab.WorktreeList.Worktrees.Count == 1
                    && tab.Stashes.Count == 1
                    && tab.WorktreeList.Submodules.Count == 1
                    && tab.Branches.Count >= 3
                    && tab.RemoteBranches.Count > 0
                    && tab.Tags.Count > 0,
                () => $"worktrees {tab.WorktreeList.Worktrees.Count}, stashes {tab.Stashes.Count}, submodules {tab.WorktreeList.Submodules.Count}, "
                    + $"branches {tab.Branches.Count}, remotes {tab.RemoteBranches.Count}, tags {tab.Tags.Count}");

            var changesButton = driver.Find<Button>("SidebarChangesButton");
            Assert.Equal(tab.ChangesTooltip, ToolTip.GetTip(changesButton));
            Assert.Equal(tab.ChangesAccessibleName, AutomationProperties.GetName(changesButton));
            Assert.Contains($"Shortcut: {SidebarHints.Modifier}+Shift+G", tab.ChangesTooltip, StringComparison.Ordinal);

            var historyButton = driver.Find<Button>("SidebarHistoryButton");
            await driver.WaitForAsync(
                () => ToolTip.GetTip(historyButton) as string == tab.HistoryTooltip
                    && tab.HistoryTooltip.Contains("2 commits", StringComparison.Ordinal),
                () => $"history tip '{ToolTip.GetTip(historyButton)}', summary '{tab.HistorySummary}'");
            Assert.Equal(tab.HistoryAccessibleName, AutomationProperties.GetName(historyButton));

            var branchesHeader = await WaitForAsync<SidebarSectionHeader>(
                driver,
                header => Equals(header.Tag, "Branches") && header.Bounds.Width > 0,
                "branches section header");
            var expandedHint = SidebarHints.SectionHeaderHint("LOCAL BRANCHES", branchesHeader.Count, isExpanded: true);
            Assert.Equal(expandedHint, ToolTip.GetTip(branchesHeader));
            Assert.Equal(expandedHint, AutomationProperties.GetName(branchesHeader));

            var branchRow = await WaitForAsync<Button>(
                driver,
                button => button.Classes.Contains("it") && button.DataContext is BranchItem { Name: "feature/demo" },
                "branch row");
            var branch = Assert.IsType<BranchItem>(branchRow.DataContext);
            Assert.Equal(branch.Tooltip, ToolTip.GetTip(branchRow));
            Assert.Equal(branch.AccessibleName, AutomationProperties.GetName(branchRow));
            Assert.Contains("feature/demo", branch.Tooltip, StringComparison.Ordinal);

            var folderRow = await WaitForAsync<Border>(
                driver,
                border => border.Classes.Contains("treeRow") && border.DataContext is SidebarFolderRow { FullName: "feature" },
                "branch folder row");
            var folder = Assert.IsType<SidebarFolderRow>(folderRow.DataContext);
            Assert.Equal("feature", ToolTip.GetTip(folderRow));
            Assert.Equal(folder.AccessibleName, AutomationProperties.GetName(folderRow));

            var worktreeRow = await WaitForAsync<Button>(
                driver,
                button => button.Classes.Contains("it") && button.DataContext is WorktreeItem,
                "worktree row");
            var worktree = Assert.IsType<WorktreeItem>(worktreeRow.DataContext);
            Assert.Equal(worktree.Tooltip, ToolTip.GetTip(worktreeRow));
            Assert.Equal(worktree.AccessibleName, AutomationProperties.GetName(worktreeRow));
            Assert.Contains(worktree.Path, worktree.Tooltip, StringComparison.Ordinal);
            Assert.Contains(worktree.ChangesText, worktree.Tooltip, StringComparison.Ordinal);
            driver.Window.MouseMove(WindowDriver.CenterOf(worktreeRow));
            await driver.WaitForAsync(
                () => ToolTip.GetIsOpen(worktreeRow),
                () => $"tip '{ToolTip.GetTip(worktreeRow)}' is not open");
            driver.Window.MouseMove(default);
            await driver.WaitForAsync(() => !ToolTip.GetIsOpen(worktreeRow));

            worktree.ActivityText = "active · <1 min ago";
            worktree.IsActive = true;
            await driver.WaitForAsync(
                () => ((string?)ToolTip.GetTip(worktreeRow))?.Contains("active · <1 min ago", StringComparison.Ordinal) == true
                    && AutomationProperties.GetName(worktreeRow)?.Contains("active · <1 min ago", StringComparison.Ordinal) == true,
                () => $"worktree tip '{ToolTip.GetTip(worktreeRow)}', name '{AutomationProperties.GetName(worktreeRow)}'");

            worktree.ActivityText = string.Empty;
            worktree.IsActive = false;
            await driver.WaitForAsync(
                () => ToolTip.GetTip(worktreeRow) as string == worktree.Tooltip
                    && !worktree.Tooltip.Contains("idle", StringComparison.OrdinalIgnoreCase),
                () => $"worktree tip '{ToolTip.GetTip(worktreeRow)}'");

            var remoteRow = await WaitForAsync<Border>(
                driver,
                border => border.Classes.Contains("treeRow") && border.DataContext is SidebarRefItem { Name: "origin/main" },
                "remote branch row");
            var remote = Assert.IsType<SidebarRefItem>(remoteRow.DataContext);
            Assert.Equal(remote.Tooltip, ToolTip.GetTip(remoteRow));
            Assert.Equal(remote.AccessibleName, AutomationProperties.GetName(remoteRow));
            Assert.Contains("Remote branch: origin/main", remote.Tooltip, StringComparison.Ordinal);

            var tagRow = await WaitForAsync<Border>(
                driver,
                border => border.Classes.Contains("treeRow") && border.DataContext is SidebarRefItem { Name: "v1.0" },
                "tag row");
            var tag = Assert.IsType<SidebarRefItem>(tagRow.DataContext);
            Assert.Equal(tag.Tooltip, ToolTip.GetTip(tagRow));
            Assert.Equal(tag.AccessibleName, AutomationProperties.GetName(tagRow));
            Assert.Contains("Tag: v1.0", tag.Tooltip, StringComparison.Ordinal);
            Assert.DoesNotContain("Remote branch", tag.Tooltip, StringComparison.Ordinal);

            var stashRow = await WaitForAsync<Button>(
                driver,
                button => button.DataContext is StashItem,
                "stash row");
            var stash = Assert.IsType<StashItem>(stashRow.DataContext);
            Assert.Equal(stash.Tooltip, ToolTip.GetTip(stashRow));
            Assert.Equal(stash.AccessibleName, AutomationProperties.GetName(stashRow));
            Assert.Contains(stash.RefName, stash.Tooltip, StringComparison.Ordinal);
            Assert.Contains(StashMessage, stash.Tooltip, StringComparison.Ordinal);

            var submoduleRow = await WaitForAsync<Button>(
                driver,
                button => button.DataContext is SubmoduleItem,
                "submodule row");
            var submodule = Assert.IsType<SubmoduleItem>(submoduleRow.DataContext);
            Assert.Equal(submodule.Tooltip, ToolTip.GetTip(submoduleRow));
            Assert.Equal(submodule.AccessibleName, AutomationProperties.GetName(submoduleRow));
            Assert.Contains(submodule.Path, submodule.Tooltip, StringComparison.Ordinal);
            Assert.Contains("Double-click to ", submodule.Tooltip, StringComparison.Ordinal);

            var newWorktreeButton = driver.Find<Button>("NewWorktreeButton");
            Assert.Equal(SidebarHints.NewWorktreeTooltip, ToolTip.GetTip(newWorktreeButton));

            driver.ViewModel.SidebarBranchesExpanded = false;
            await driver.WaitForAsync(
                () => !branchesHeader.IsExpanded
                    && ToolTip.GetTip(branchesHeader) as string == SidebarHints.SectionHeaderHint(
                        "LOCAL BRANCHES",
                        branchesHeader.Count,
                        isExpanded: false),
                () => $"expanded {branchesHeader.IsExpanded}, tip '{ToolTip.GetTip(branchesHeader)}'");
            Assert.Equal(ToolTip.GetTip(branchesHeader) as string, AutomationProperties.GetName(branchesHeader));
        });
    }

    [Fact]
    public async Task UpdateAllInTheHeaderMenu_HasTheGestureAndIsEnabled()
    {
        using var repo = HistoryRepo.Create(1);

        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            driver.ViewModel.SidebarBranchesExpanded = true;
            var header = await WaitForAsync<SidebarSectionHeader>(
                driver,
                header => Equals(header.Tag, "Branches"),
                "branches header");
            var flyout = Assert.IsType<MenuFlyout>(header.ContextFlyout);
            var item = Assert.IsType<MenuItem>(Assert.Single(flyout.Items));
            var main = driver.Window.FindControl<MenuItem>("UpdateAllMenuItem")!;

            flyout.ShowAt(header);
            await driver.WaitForAsync(
                () => main.InputGesture is not null && Equals(item.InputGesture, main.InputGesture) && item.IsEffectivelyEnabled,
                () => $"gesture '{item.InputGesture}', enabled {item.IsEffectivelyEnabled}");
            flyout.Hide();
        });
    }

    private static async Task<T> WaitForAsync<T>(WindowDriver driver, Func<T, bool> match, string description)
        where T : Control
    {
        T? Find() => driver.Window.GetVisualDescendants()
            .OfType<T>()
            .FirstOrDefault(control => control.IsEffectivelyVisible && control.Bounds.Width > 0 && match(control));

        await driver.WaitForAsync(
            () => Find() is not null,
            () => $"No visible {description}.");
        return Find()!;
    }
}
