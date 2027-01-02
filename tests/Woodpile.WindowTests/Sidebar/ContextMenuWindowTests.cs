using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests.Sidebar;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ContextMenuWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task HeadCommit_KeepsTheItemsThatDoNotApplyGreyWithAReason()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);

            var items = await OpenCommitMenuAsync(driver, "First");

            Assert.Equal(
                [
                    "Open in new window", "Browse files at this commit", "-",
                    "Create branch…", "Create tag…", "Create worktree…", "-",
                    "Cherry-pick… (off)", "Revert…", "Merge into main… (off)", "Checkout detached… (off)", "-",
                    "Reset main to here", "Edit history", "-",
                    "Copy SHA",
                ],
                Describe(items));
            Assert.Single(items.OfType<MenuItem>(), item => item.Classes.Contains("defaultAction"));
            Assert.Equal(
                ["Soft, keep staged…", "Mixed, keep in working tree…", "-", "Hard, discard changes…"],
                Describe(Item(items, "Reset main to here").Items));
            Assert.Equal(
                ["Reword…", "Fixup into previous (off)", "Drop…", "-", "Rebase interactively… (off)"],
                Describe(Item(items, "Edit history").Items));
            await AssertTipOpensAsync(driver, Item(items, "Cherry-pick…"), DisabledActionRules.HeadCommitReason);

            var editHistory = Item(items, "Edit history");
            // Hover the parent like a user does. A submenu that the code opens closes again on the next move.
            var window = WindowDriver.WindowOf(editHistory);
            window.MouseMove(WindowDriver.CenterOf(editHistory));
            await driver.WaitForAsync(() => editHistory.IsSubMenuOpen);
            var fixup = Item(editHistory.Items, "Fixup into previous");
            await driver.WaitForAsync(() => fixup is { Bounds.Width: > 0 } && fixup.IsEffectivelyVisible);
            await AssertTipOpensAsync(driver, fixup, DisabledActionRules.FixupRootCommitHint);
        });
    }

    [Fact]
    public async Task DetachedHead_NamesHeadInsteadOfABranch()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        repo.Run("checkout", "--quiet", "--detach");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);

            var headers = Describe(await OpenCommitMenuAsync(driver, "First"));

            Assert.Contains("Merge into HEAD… (off)", headers);
            Assert.Contains("Reset HEAD to here", headers);
        });
    }

    [Fact]
    public async Task BranchNameWithUnderscore_KeepsItInTheMenu()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        repo.Run("switch", "--quiet", "-c", "my_branch");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);

            var items = await OpenCommitMenuAsync(driver, "First");

            Assert.Contains("Reset my__branch to here", Describe(items));
        });
    }

    [Fact]
    public async Task CurrentAndOtherBranch_ShowTheSameItems()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        repo.Branch("side");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);

            Assert.Equal(
                [
                    "Checkout (off)", "-",
                    "Merge into main… (off)", "Rebase main onto this branch… (off)", "Compare with HEAD", "-",
                    "Pull (off)", "Fast-forward (off)", "Push (off)", "Remote", "Create pull request… (off)", "-",
                    "New branch from here…", "New worktree…", "-",
                    "Copy branch name", "Rename…", "Delete… (off)",
                ],
                Describe(await OpenBranchMenuAsync(driver, "main")));
            WindowDriver.Press(driver.Window, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !driver.Window.GetVisualDescendants().OfType<MenuFlyoutPresenter>().Any());

            var other = await OpenBranchMenuAsync(driver, "side");

            Assert.Equal(
                [
                    "Checkout", "-",
                    "Merge into main…", "Rebase main onto this branch…", "Compare with HEAD", "-",
                    "Pull (off)", "Fast-forward (off)", "Push (off)", "Remote", "Create pull request… (off)", "-",
                    "New branch from here…", "New worktree…", "-",
                    "Copy branch name", "Rename…", "Delete…",
                ],
                Describe(other));
            Assert.Equal(["Push… (off)", "-", "Track other…", "Stop tracking (off)"], Describe(Item(other, "Remote").Items));
            await AssertTipOpensAsync(driver, Item(other, "Fast-forward"), DisabledActionRules.NoUpstreamReason);
        });
    }

    private static async Task<ItemCollection> OpenCommitMenuAsync(WindowDriver driver, string subject)
    {
        var list = driver.Find<ListBox>("HistoryList");
        bool IsRow(Control row) => row.DataContext is HistoryRow { Subject: var value } && value == subject;
        await driver.WaitForAsync(() => list.GetRealizedContainers().Any(row => IsRow(row) && row.Bounds.Width > 0));
        WindowDriver.Click(list.GetRealizedContainers().First(IsRow));
        await driver.WaitForAsync(() => driver.Tab.CommitDetails.SelectedCommit?.Subject == subject);
        var selected = driver.Tab.CommitDetails.SelectedCommit!;
        await driver.WaitForAsync(() => driver.Tab.GetCachedRewriteEligibility(selected) is not null);
        list.RaiseEvent(new ContextRequestedEventArgs());
        return await WaitForMenuAsync(driver);
    }

    private static async Task<ItemCollection> OpenBranchMenuAsync(WindowDriver driver, string name)
    {
        driver.ViewModel.SidebarBranchesExpanded = true;
        Button? Row() => driver.Window.GetVisualDescendants().OfType<Button>().SingleOrDefault(button =>
            button.Classes.Contains("it") && button.DataContext is BranchItem { Name: var value } && value == name);
        await driver.WaitForAsync(() => Row() is { Bounds.Width: > 0 });
        Row()!.RaiseEvent(new ContextRequestedEventArgs());
        return await WaitForMenuAsync(driver);
    }

    private static async Task<ItemCollection> WaitForMenuAsync(WindowDriver driver)
    {
        MenuFlyoutPresenter? Menu() => driver.Window.GetVisualDescendants().OfType<MenuFlyoutPresenter>().FirstOrDefault();
        await driver.WaitForAsync(() => Menu() is { Bounds.Width: > 0, ItemCount: > 0 });
        return Menu()!.Items;
    }

    private static MenuItem Item(ItemCollection items, string header) =>
        items.OfType<MenuItem>().Single(item => Equals(item.Header, header));

    private static string[] Describe(ItemCollection items) =>
        items.Cast<object>()
            .Select(item => item is MenuItem menuItem ? $"{menuItem.Header}{(menuItem.IsEnabled ? string.Empty : " (off)")}" : "-")
            .ToArray();

    private static async Task AssertTipOpensAsync(WindowDriver driver, MenuItem item, string reason)
    {
        Assert.Equal(reason, ToolTip.GetTip(item));
        var target = WindowDriver.WindowOf(item);
        target.MouseMove(WindowDriver.CenterOf(item));
        await driver.WaitForAsync(() => ToolTip.GetIsOpen(item), () => $"the tip of '{item.Header}' is not open");
    }
}
