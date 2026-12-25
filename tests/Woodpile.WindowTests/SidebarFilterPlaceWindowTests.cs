using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Woodpile.App.ViewModels;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>Clearing the sidebar filter gives back the place from before the filter.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SidebarFilterPlaceWindowTests(HeadlessApp app)
{
    private const int Rows = 500;
    private const int FullRows = Rows + 2;
    private const int FilteredRows = 101;

    [Fact]
    public async Task ClearFilter_RestoresThePlaceFromBeforeTheFilter()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            SetFilter(driver, "big/002");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);

            SetFilter(driver, string.Empty);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && FirstVisibleRow(driver)?.Key == scrolled.Key,
                () => $"rows {scrolled.Tree.Count}, first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");

            var after = FirstVisibleRow(driver);
            Assert.NotNull(after);
            Assert.True(Math.Abs(after.Value.Y - scrolled.Y) <= 1, $"Y is {after.Value.Y}, was {scrolled.Y}.");
        });
    }

    [Fact]
    public async Task ClearFilter_AfterARowWasSelectedDuringTheFilter_ShowsTheSelectedRow()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            SetFilter(driver, "big/002");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);

            scrolled.Tree.Click("00210");
            await driver.WaitForAsync(() => scrolled.Tree.Selected == "00210", () => scrolled.Tree.State);
            driver.Find<TextBox>("SidebarFilterBox").Focus(NavigationMethod.Directional);

            SetFilter(driver, string.Empty);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && IsRowVisible(driver, "big/00210"),
                () => $"rows {scrolled.Tree.Count}, selected {scrolled.Tree.Selected}, first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");
            Assert.Equal("00210", scrolled.Tree.Selected);
        });
    }

    [Fact]
    public async Task ClearFilter_AfterTwoFilterChanges_RestoresThePlaceFromBeforeTheFilter()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            SetFilter(driver, "big/00");
            await WaitForFilterAsync(driver, scrolled, Rows + 1);

            SetFilter(driver, "big/002");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);

            SetFilter(driver, string.Empty);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && FirstVisibleRow(driver)?.Key == scrolled.Key,
                () => $"rows {scrolled.Tree.Count}, first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");

            var after = FirstVisibleRow(driver);
            Assert.NotNull(after);
            Assert.True(Math.Abs(after.Value.Y - scrolled.Y) <= 1, $"Y is {after.Value.Y}, was {scrolled.Y}.");
        });
    }

    [Fact]
    public async Task ClearFilter_ThatHidesNoRow_RestoresThePlaceFromBeforeTheFilter()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            // Every branch name has an "i", so the rows do not change and SidebarRowsChanging never comes.
            SetFilter(driver, "i");
            await WaitForFilterAsync(driver, scrolled, FullRows);

            SetFilter(driver, string.Empty);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && FirstVisibleRow(driver)?.Key == scrolled.Key,
                () => $"rows {scrolled.Tree.Count}, first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");

            var after = FirstVisibleRow(driver);
            Assert.NotNull(after);
            Assert.True(Math.Abs(after.Value.Y - scrolled.Y) <= 1, $"Y is {after.Value.Y}, was {scrolled.Y}.");
        });
    }

    [Fact]
    public async Task FilterAppliedWhileTabIsInactive_ClearAfterReturning_RestoresTheOriginalPlace()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        using var otherRepo = TreeListRepo.CreateBig(TreeKind.Branches, 10);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            var tab = driver.Tab;
            var otherTab = await OpenSecondTabAsync(driver, otherRepo);
            await SwitchToAsync(driver, tab);
            await driver.WaitForAsync(
                () => FirstVisibleRow(driver)?.Key == scrolled.Key,
                () => $"first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");

            // The switch comes before the 150 ms filter timer, so the filter applies on the inactive tab.
            SetFilter(driver, "big/002");
            driver.ViewModel.ActiveTab = otherTab;
            await driver.WaitForAsync(() => tab.Branches.Count == FilteredRows, () => $"{tab.Branches.Count} rows on the inactive tab");

            await SwitchToAsync(driver, tab);
            // The revisit shows the filtered rows at the top, not the saved unfiltered place.
            await driver.WaitForAsync(
                () => scrolled.Scroll.Offset.Y == 0 && FirstVisibleRow(driver)?.Key == "heads/big",
                () => $"first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");
            SetFilter(driver, "big/0021");
            await WaitForFilterAsync(driver, scrolled, 11);

            SetFilter(driver, string.Empty);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && FirstVisibleRow(driver)?.Key == scrolled.Key,
                () => $"rows {scrolled.Tree.Count}, first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");

            var after = FirstVisibleRow(driver);
            Assert.NotNull(after);
            Assert.True(Math.Abs(after.Value.Y - scrolled.Y) <= 1, $"Y is {after.Value.Y}, was {scrolled.Y}.");
        });
    }

    [Fact]
    public async Task ClearAppliedWhileTabIsInactive_NextFilterSession_CapturesAFreshPlace()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        using var otherRepo = TreeListRepo.CreateBig(TreeKind.Branches, 10);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            var tab = driver.Tab;
            var otherTab = await OpenSecondTabAsync(driver, otherRepo);
            await SwitchToAsync(driver, tab);
            await driver.WaitForAsync(
                () => FirstVisibleRow(driver)?.Key == scrolled.Key,
                () => $"first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");

            SetFilter(driver, "big/002");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);

            // The switch comes before the timer, so the clear applies on the inactive tab.
            SetFilter(driver, string.Empty);
            driver.ViewModel.ActiveTab = otherTab;
            await driver.WaitForAsync(() => tab.Branches.Count == FullRows, () => $"{tab.Branches.Count} rows on the inactive tab");

            await SwitchToAsync(driver, tab);
            var fresh = await ScrollToFractionAsync(driver, 2.0 / 3);
            Assert.NotEqual(scrolled.Key, fresh.Key);

            SetFilter(driver, "big/002");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);

            SetFilter(driver, string.Empty);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && FirstVisibleRow(driver)?.Key == fresh.Key,
                () => $"rows {scrolled.Tree.Count}, first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");

            var after = FirstVisibleRow(driver);
            Assert.NotNull(after);
            Assert.True(Math.Abs(after.Value.Y - fresh.Y) <= 1, $"Y is {after.Value.Y}, was {fresh.Y}.");
        });
    }

    [Fact]
    public async Task ClearAppliedWhileTabIsInactive_OnReturn_RestoresTheOriginalPlace()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        using var otherRepo = TreeListRepo.CreateBig(TreeKind.Branches, 10);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            var tab = driver.Tab;
            var otherTab = await OpenSecondTabAsync(driver, otherRepo);
            await SwitchToAsync(driver, tab);
            await driver.WaitForAsync(
                () => FirstVisibleRow(driver)?.Key == scrolled.Key,
                () => $"first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");

            SetFilter(driver, "big/002");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);

            // The switch comes before the timer, so the clear applies on the inactive tab.
            SetFilter(driver, string.Empty);
            driver.ViewModel.ActiveTab = otherTab;
            await driver.WaitForAsync(() => tab.Branches.Count == FullRows, () => $"{tab.Branches.Count} rows on the inactive tab");

            await SwitchToAsync(driver, tab);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && FirstVisibleRow(driver)?.Key == scrolled.Key,
                () => $"rows {scrolled.Tree.Count}, first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");

            var after = FirstVisibleRow(driver);
            Assert.NotNull(after);
            Assert.True(Math.Abs(after.Value.Y - scrolled.Y) <= 1, $"Y is {after.Value.Y}, was {scrolled.Y}.");
        });
    }

    [Fact]
    public async Task ClearAppliedWhileTabIsInactive_AfterSelectingDuringTheFilter_OnReturn_ShowsTheSelectedRow()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        using var otherRepo = TreeListRepo.CreateBig(TreeKind.Branches, 10);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            var tab = driver.Tab;
            var otherTab = await OpenSecondTabAsync(driver, otherRepo);
            await SwitchToAsync(driver, tab);
            await driver.WaitForAsync(
                () => FirstVisibleRow(driver)?.Key == scrolled.Key,
                () => $"first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");

            SetFilter(driver, "big/002");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);
            scrolled.Tree.Click("00210");
            await driver.WaitForAsync(() => scrolled.Tree.Selected == "00210", () => scrolled.Tree.State);
            driver.Find<TextBox>("SidebarFilterBox").Focus(NavigationMethod.Directional);

            // The switch comes before the timer, so the clear applies on the inactive tab.
            SetFilter(driver, string.Empty);
            driver.ViewModel.ActiveTab = otherTab;
            await driver.WaitForAsync(() => tab.Branches.Count == FullRows, () => $"{tab.Branches.Count} rows on the inactive tab");

            await SwitchToAsync(driver, tab);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && scrolled.Scroll.Offset.Y > 0 && scrolled.Tree.Selected == "00210" && IsRowVisible(driver, "big/00210"),
                () => $"rows {scrolled.Tree.Count}, selected {scrolled.Tree.Selected}, first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");
        });
    }

    [Fact]
    public async Task FilterChangeWhileInactive_DropsSelectedRow_ClearRestoresOriginalPlace()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        using var otherRepo = TreeListRepo.CreateBig(TreeKind.Branches, 10);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            var tab = driver.Tab;
            var otherTab = await OpenSecondTabAsync(driver, otherRepo);
            await SwitchToAsync(driver, tab);
            await driver.WaitForAsync(() => FirstVisibleRow(driver)?.Key == scrolled.Key);

            SetFilter(driver, "big/002");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);
            scrolled.Tree.Click("00210");
            await driver.WaitForAsync(() => scrolled.Tree.Selected == "00210", () => scrolled.Tree.State);
            driver.Find<TextBox>("SidebarFilterBox").Focus(NavigationMethod.Directional);

            SetFilter(driver, "big/003");
            driver.ViewModel.ActiveTab = otherTab;
            await driver.WaitForAsync(
                () => tab.Branches.IndexOfKey("leaf:big/00310") >= 0 && tab.Branches.IndexOfKey("leaf:big/00210") < 0,
                () => $"{tab.Branches.Count} rows on the inactive tab");

            await SwitchToAsync(driver, tab);
            await driver.WaitForAsync(() => scrolled.Scroll.Offset.Y == 0);
            SetFilter(driver, string.Empty);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && scrolled.Tree.Selected == string.Empty && FirstVisibleRow(driver)?.Key == scrolled.Key,
                () => $"rows {scrolled.Tree.Count}, selected {scrolled.Tree.Selected}, first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");
            var after = FirstVisibleRow(driver);
            Assert.NotNull(after);
            Assert.True(Math.Abs(after.Value.Y - scrolled.Y) <= 1, $"Y is {after.Value.Y}, was {scrolled.Y}.");
        });
    }

    [Fact]
    public async Task ClearWhileInactive_ReturnThenNewFilter_RestoresTheSamePlace()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        using var otherRepo = TreeListRepo.CreateBig(TreeKind.Branches, 10);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            var tab = driver.Tab;
            var otherTab = await OpenSecondTabAsync(driver, otherRepo);
            await SwitchToAsync(driver, tab);
            await driver.WaitForAsync(() => FirstVisibleRow(driver)?.Key == scrolled.Key);
            SetFilter(driver, "big/002");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);

            SetFilter(driver, string.Empty);
            driver.ViewModel.ActiveTab = otherTab;
            await driver.WaitForAsync(() => tab.Branches.Count == FullRows);
            await SwitchToAsync(driver, tab);
            await driver.WaitForAsync(() => FirstVisibleRow(driver)?.Key == scrolled.Key);

            SetFilter(driver, "big/003");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);
            SetFilter(driver, string.Empty);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && FirstVisibleRow(driver)?.Key == scrolled.Key,
                () => $"rows {scrolled.Tree.Count}, first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");
            var after = FirstVisibleRow(driver);
            Assert.NotNull(after);
            Assert.True(Math.Abs(after.Value.Y - scrolled.Y) <= 1, $"Y is {after.Value.Y}, was {scrolled.Y}.");
        });
    }

    [Fact]
    public async Task FilterChangeThatDropsTheSelectedRow_Clear_RestoresTheOriginalPlace()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            SetFilter(driver, "big/002");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);

            scrolled.Tree.Click("00210");
            await driver.WaitForAsync(() => scrolled.Tree.Selected == "00210", () => scrolled.Tree.State);
            driver.Find<TextBox>("SidebarFilterBox").Focus(NavigationMethod.Directional);

            // 00210 no longer matches, so the rebuild clears the selection.
            SetFilter(driver, "big/003");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);
            await driver.WaitForAsync(() => scrolled.Tree.Selected == string.Empty, () => scrolled.Tree.State);

            SetFilter(driver, string.Empty);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && scrolled.Tree.Selected == string.Empty && FirstVisibleRow(driver)?.Key == scrolled.Key,
                () => $"rows {scrolled.Tree.Count}, selected {scrolled.Tree.Selected}, first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");

            var after = FirstVisibleRow(driver);
            Assert.NotNull(after);
            Assert.True(Math.Abs(after.Value.Y - scrolled.Y) <= 1, $"Y is {after.Value.Y}, was {scrolled.Y}.");
        });
    }

    [Fact]
    public async Task ClearFilter_AfterSelectingDuringTheFilterAndTypingMoreThatStillMatches_ShowsTheSelectedRow()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            SetFilter(driver, "big/002");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);

            scrolled.Tree.Click("00210");
            await driver.WaitForAsync(() => scrolled.Tree.Selected == "00210", () => scrolled.Tree.State);

            // 00210 still matches: the row stays selected over the rebuild.
            SetFilter(driver, "big/0021");
            await WaitForFilterAsync(driver, scrolled, 11);
            await driver.WaitForAsync(() => scrolled.Tree.Selected == "00210", () => scrolled.Tree.State);
            driver.Find<TextBox>("SidebarFilterBox").Focus(NavigationMethod.Directional);

            SetFilter(driver, string.Empty);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && scrolled.Scroll.Offset.Y > 0 && scrolled.Tree.Selected == "00210" && IsRowVisible(driver, "big/00210"),
                () => $"rows {scrolled.Tree.Count}, selected {scrolled.Tree.Selected}, first visible {FirstVisibleRow(driver)}, offset {scrolled.Scroll.Offset.Y}");
        });
    }

    [Fact]
    public async Task ClearFilter_AfterSelectingARowInACollapsedFolder_ExpandsTheFolderAndShowsTheRow()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        await app.RunAsync(async driver =>
        {
            var tree = await TreeListView.OpenAsync(driver, repo, TreeKind.Branches);
            await tree.OpenAllFoldersAsync();
            var scroll = driver.Find<ScrollViewer>("SidebarScrollViewer");

            tree.ClickChevron("big");
            await driver.WaitForAsync(() => tree.Rows == "> big\nmain", () => tree.State);

            SetFilter(driver, "big/00210");
            await driver.WaitForAsync(
                () => tree.Rows == "v big\n  00210" && scroll.Offset.Y == 0,
                () => $"{tree.Rows}, offset {scroll.Offset.Y}");

            tree.Click("00210");
            await driver.WaitForAsync(() => tree.Selected == "00210", () => tree.State);
            driver.Find<TextBox>("SidebarFilterBox").Focus(NavigationMethod.Directional);

            SetFilter(driver, string.Empty);
            await driver.WaitForAsync(
                () => tree.Count == FullRows && tree.Selected == "00210" && IsRowVisible(driver, "big/00210"),
                () => $"rows {tree.Count}, selected {tree.Selected}, first visible {FirstVisibleRow(driver)}, offset {scroll.Offset.Y}");
        });
    }

    [Fact]
    public async Task ClearFilter_AfterClickingTheSameRowDuringTheFilter_ShowsThatRow()
    {
        using var repo = TreeListRepo.CreateBig(TreeKind.Branches, Rows);
        await app.RunAsync(async driver =>
        {
            var scrolled = await OpenScrolledAsync(driver, repo);
            scrolled.Tree.Click("00210");
            await driver.WaitForAsync(() => scrolled.Tree.Selected == "00210", () => scrolled.Tree.State);

            // Scroll away from the selected row, so restoring the old place would not show it.
            var place = await ScrollToFractionAsync(driver, 1.0 / 3);
            Assert.False(IsRowVisible(driver, "big/00210"));

            SetFilter(driver, "big/002");
            await WaitForFilterAsync(driver, scrolled, FilteredRows);

            scrolled.Tree.Click("00210");
            await driver.WaitForAsync(() => scrolled.Tree.Selected == "00210", () => scrolled.Tree.State);
            driver.Find<TextBox>("SidebarFilterBox").Focus(NavigationMethod.Directional);

            SetFilter(driver, string.Empty);
            await driver.WaitForAsync(
                () => scrolled.Tree.Count == FullRows && scrolled.Scroll.Offset.Y > 0 && scrolled.Tree.Selected == "00210" && IsRowVisible(driver, "big/00210"),
                () => $"rows {scrolled.Tree.Count}, selected {scrolled.Tree.Selected}, first visible {FirstVisibleRow(driver)}, old place {place}, offset {scrolled.Scroll.Offset.Y}");
        });
    }

    private sealed record ScrolledSidebar(TreeListView Tree, ScrollViewer Scroll, string Key, double Y);

    private static async Task<ScrolledSidebar> OpenScrolledAsync(WindowDriver driver, TempRepo repo)
    {
        var tree = await TreeListView.OpenAsync(driver, repo, TreeKind.Branches);
        await tree.OpenAllFoldersAsync();
        var scroll = driver.Find<ScrollViewer>("SidebarScrollViewer");
        await driver.WaitForAsync(
            () => tree.Count == FullRows && scroll.Extent.Height > scroll.Viewport.Height,
            () => $"{tree.Count} rows, extent {scroll.Extent.Height}, viewport {scroll.Viewport.Height}");

        var first = await ScrollToFractionAsync(driver, 1.0 / 3);
        return new ScrolledSidebar(tree, scroll, first.Key, first.Y);
    }

    private static async Task<(string Key, double Y)> ScrollToFractionAsync(WindowDriver driver, double fraction)
    {
        var scroll = driver.Find<ScrollViewer>("SidebarScrollViewer");
        scroll.UpdateLayout();
        scroll.Offset = new Vector(0, scroll.Extent.Height * fraction);
        scroll.UpdateLayout();
        await driver.WaitForAsync(
            () => scroll.Offset.Y > 0 && FirstVisibleRow(driver) is { Key: var key } && key.StartsWith("leaf:", StringComparison.Ordinal),
            () => $"offset {scroll.Offset.Y}, first visible {FirstVisibleRow(driver)}");
        return FirstVisibleRow(driver)!.Value;
    }

    private static async Task<RepoTabViewModel> OpenSecondTabAsync(WindowDriver driver, TempRepo repo)
    {
        var tab = await driver.OpenAsync(repo, commits: 1);
        await driver.WaitForAsync(() => tab.Branches.Count == 12, () => $"{tab.Branches.Count} rows on the second tab");
        return tab;
    }

    private static async Task SwitchToAsync(WindowDriver driver, RepoTabViewModel tab)
    {
        driver.ViewModel.ActiveTab = tab;
        // Let the posted ShowTabPlace run before the caller reads or changes the place.
        await Task.Yield();
        await driver.WaitForAsync(() => ReferenceEquals(driver.ViewModel.ActiveTab, tab));
    }

    private static async Task WaitForFilterAsync(WindowDriver driver, ScrolledSidebar scrolled, int rows)
    {
        await driver.WaitForAsync(
            () => scrolled.Tree.Count == rows && scrolled.Scroll.Offset.Y == 0,
            () => $"{scrolled.Tree.Count} rows, offset {scrolled.Scroll.Offset.Y}");
    }

    private static void SetFilter(WindowDriver driver, string filter) =>
        driver.Find<TextBox>("SidebarFilterBox").Text = filter;

    private static (string Key, double Y)? FirstVisibleRow(WindowDriver driver)
    {
        var scroll = driver.Find<ScrollViewer>("SidebarScrollViewer");
        foreach (var name in new[] { "LocalBranchesList", "RemoteBranchesList", "TagsList" })
        {
            var list = driver.Find<ListBox>(name);
            if (!list.IsEffectivelyVisible)
            {
                continue;
            }

            var first = list.GetRealizedContainers()
                .Where(row => row.IsVisible)
                .Select(row => (Row: row, Y: row.TranslatePoint(default, scroll)?.Y ?? -1))
                .Where(row => row.Y >= 0 && row.Y < scroll.Viewport.Height)
                .OrderBy(row => row.Y)
                .FirstOrDefault();
            if (first.Row?.DataContext is ITreeRow { Key: var key })
            {
                return (key, first.Y);
            }
        }

        return null;
    }

    private static bool IsRowVisible(WindowDriver driver, string branchName)
    {
        var scroll = driver.Find<ScrollViewer>("SidebarScrollViewer");
        var list = driver.Find<ListBox>("LocalBranchesList");
        return list.GetRealizedContainers()
            .Where(row => row.IsVisible && row.DataContext is BranchItem { Name: var name } && name == branchName)
            .Any(row => row.TranslatePoint(default, scroll) is { } point && point.Y >= 0 && point.Y < scroll.Viewport.Height);
    }
}
