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

    private sealed record ScrolledSidebar(TreeListView Tree, ScrollViewer Scroll, string Key, double Y);

    private static async Task<ScrolledSidebar> OpenScrolledAsync(WindowDriver driver, TempRepo repo)
    {
        var tree = await TreeListView.OpenAsync(driver, repo, TreeKind.Branches);
        await tree.OpenAllFoldersAsync();
        var scroll = driver.Find<ScrollViewer>("SidebarScrollViewer");
        await driver.WaitForAsync(
            () => tree.Count == FullRows && scroll.Extent.Height > scroll.Viewport.Height,
            () => $"{tree.Count} rows, extent {scroll.Extent.Height}, viewport {scroll.Viewport.Height}");

        scroll.UpdateLayout();
        scroll.Offset = new Vector(0, scroll.Extent.Height / 3);
        scroll.UpdateLayout();
        await driver.WaitForAsync(
            () => scroll.Offset.Y > 0 && FirstVisibleRow(driver) is { Key: var key } && key.StartsWith("leaf:", StringComparison.Ordinal),
            () => $"offset {scroll.Offset.Y}, first visible {FirstVisibleRow(driver)}");
        var first = FirstVisibleRow(driver)!.Value;
        return new ScrolledSidebar(tree, scroll, first.Key, first.Y);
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
