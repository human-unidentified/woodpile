using System.Globalization;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Woodpile.App.ViewModels;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;
using Xunit.Abstractions;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class HistoryWindowTests(HeadlessApp app, ITestOutputHelper output)
{
    private const int CommitCount = 300;

    [Fact]
    public async Task HistoryGraphSplitterDrag_PersistsAcrossTabsAndReopen()
    {
        using var first = HistoryRepo.Create(3);
        using var second = HistoryRepo.Create(3);
        var draggedWidth = 0.0;
        object? previousViewModel = null;
        await app.RunAsync(async driver =>
        {
            previousViewModel = driver.ViewModel;
            var firstTab = await driver.OpenAsync(first, commits: 3);
            var secondTab = await driver.OpenAsync(second, commits: 3);
            driver.Press(PhysicalKey.Tab, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => driver.ViewModel.ActiveTab == firstTab);
            var window = driver.Window;
            var header = driver.Find<Grid>("HistoryHeaderGrid");
            var splitter = driver.Find<GridSplitter>("HistoryGraphSplitter");
            var history = new HistoryView(driver);
            await driver.WaitForAsync(() => history.Rows.Count > 0, () => history.Place);
            window.UpdateLayout();
            var before = header.ColumnDefinitions[0].ActualWidth;
            var point = WindowDriver.CenterOf(splitter);
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            for (var step = 1; step <= 10; step++)
            {
                window.MouseMove(point + new Point(step * 10, 0), RawInputModifiers.LeftMouseButton);
            }

            window.MouseUp(point + new Point(100, 0), MouseButton.Left);
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            window.UpdateLayout();
            await driver.WaitForAsync(() => header.ColumnDefinitions[0].ActualWidth > before + 50,
                () => $"before {before}, header {header.ColumnDefinitions[0].ActualWidth}, splitter {point}");
            var dragged = header.ColumnDefinitions[0].ActualWidth;
            draggedWidth = dragged;
            await driver.WaitForAsync(() => HistoryView.ViewOf(history.Rows[0]) is Grid row
                && Math.Abs(row.ColumnDefinitions[0].ActualWidth - dragged) < 0.5);

            using (var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(HeadlessApp.ProfileFolder, "settings.json"))))
            {
                var saved = settings.RootElement.GetProperty("repositories").EnumerateObject()
                    .Single(entry => string.Equals(entry.Name, first.RepoPath, StringComparison.OrdinalIgnoreCase))
                    .Value.GetProperty("historyGraphWidth").GetDouble();
                Assert.Equal(dragged, saved, 1);
                output.WriteLine($"Graph width before drag: {before}; after drag: {dragged}; saved: {saved}");
            }

            driver.Press(PhysicalKey.Tab, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => driver.ViewModel.ActiveTab == secondTab);
            driver.Press(PhysicalKey.Tab, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => driver.ViewModel.ActiveTab == firstTab);
            await driver.WaitForAsync(() => Math.Abs(header.ColumnDefinitions[0].ActualWidth - dragged) < 0.5);
            output.WriteLine($"Graph width after tab switch: {header.ColumnDefinitions[0].ActualWidth}");

            driver.ViewModel.CloseTab(firstTab);
            var reopened = await driver.OpenAsync(first, commits: 3);
            Assert.NotSame(firstTab, reopened);
            await driver.WaitForAsync(() => Math.Abs(header.ColumnDefinitions[0].ActualWidth - dragged) < 0.5);
            Assert.Equal(dragged, reopened.HistoryColumns.GraphWidth, 1);
            await driver.WaitForAsync(() => history.Rows.Count > 0
                && HistoryView.ViewOf(history.Rows[0]) is Grid row
                && Math.Abs(row.ColumnDefinitions[0].ActualWidth - dragged) < 0.5);
            output.WriteLine($"Graph width after fresh tab: {header.ColumnDefinitions[0].ActualWidth}");
            driver.Window.Close();
            await driver.ConfirmCloseAsync(driver.Window);
            await driver.WaitForAsync(() => !driver.Window.IsVisible);
        });

        using (var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(HeadlessApp.ProfileFolder, "settings.json"))))
        {
            var saved = settings.RootElement.GetProperty("repositories").EnumerateObject()
                .Single(entry => string.Equals(entry.Name, first.RepoPath, StringComparison.OrdinalIgnoreCase))
                .Value.GetProperty("historyGraphWidth").GetDouble();
            Assert.Equal(draggedWidth, saved, 1);
            output.WriteLine($"Graph width on disk after close: {saved}");
        }

        await app.RunAsync(async driver =>
        {
            Assert.NotSame(previousViewModel, driver.ViewModel);
            var tab = await driver.OpenAsync(first, commits: 3);
            var header = driver.Find<Grid>("HistoryHeaderGrid");
            var history = new HistoryView(driver);
            await driver.WaitForAsync(() => history.Rows.Count > 0
                && Math.Abs(header.ColumnDefinitions[0].ActualWidth - draggedWidth) < 0.5
                && HistoryView.ViewOf(history.Rows[0]) is Grid row
                && Math.Abs(row.ColumnDefinitions[0].ActualWidth - draggedWidth) < 0.5);
            Assert.Equal(draggedWidth, tab.HistoryColumns.GraphWidth, 1);
            output.WriteLine($"Graph width after restart: {header.ColumnDefinitions[0].ActualWidth}");
        }, preserveProfile: true);
    }

    [Fact]
    public async Task HistoryColumnWidthChange_KeepsRowAndHeaderAligned()
    {
        using var repo = HistoryRepo.Create(3);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 3);
            var history = new HistoryView(driver);
            await driver.WaitForAsync(() => history.Rows.Count > 0, () => history.Place);
            var header = driver.Find<Grid>("HistoryHeaderGrid");
            header.ColumnDefinitions[4].Width = new GridLength(220);
            driver.Window.UpdateLayout();
            await driver.WaitForAsync(() =>
                HistoryView.ViewOf(history.Rows[0]) is Grid row
                && Math.Abs(row.ColumnDefinitions[4].ActualWidth - 220) < 0.5
                && Math.Abs(header.ColumnDefinitions[4].ActualWidth - 220) < 0.5);
        });
    }

    [Theory]
    [InlineData(false)]
    // A comparison makes the load replace the rows at its start.
    [InlineData(true)]
    public async Task ScopeSwitch_DoesNotNarrowTheGraphColumnWhileLoading(bool comparing)
    {
        // The branches are older than the first batch of the history, so only a later batch has them.
        using var repo = CreateRepoWithOldBranches(branches: 4, newerCommits: 600);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 609);
            var header = driver.Find<Grid>("HistoryHeaderGrid");
            var before = header.ColumnDefinitions[0].Width.Value;
            Assert.True(tab.MaxGraphLane >= 4, $"lane {tab.MaxGraphLane}");

            foreach (var showAllBranches in new[] { true, false })
            {
                var firstBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                tab.HistoryBatchGateForTests = async (batch, token) =>
                {
                    if (batch == 1)
                    {
                        firstBatch.TrySetResult();
                        await release.Task.WaitAsync(token);
                    }
                };

                if (comparing)
                {
                    var rows = tab.HistoryItems!;
                    await tab.CommitDetails.ShowCommitComparisonAsync((HistoryRow)rows[1]!, (HistoryRow)rows[0]!);
                }

                var load = tab.SetHistoryScopeAsync(showAllBranches);
                await driver.WaitForAsync(() => firstBatch.Task.IsCompleted);

                Assert.Equal(500, tab.HistoryItems?.Count);
                Assert.Equal(before, header.ColumnDefinitions[0].Width.Value);

                release.TrySetResult();
                await load;
                Assert.Equal(before, header.ColumnDefinitions[0].Width.Value);
            }

            tab.HistoryBatchGateForTests = null;
        });
    }

    private static TempRepo CreateRepoWithOldBranches(int branches, int newerCommits)
    {
        var stream = new StringBuilder();
        var mark = 0;
        int Commit(string branch, params int[] parents)
        {
            mark++;
            stream.Append(CultureInfo.InvariantCulture, $"commit refs/heads/{branch}\nmark :{mark}\n")
                .Append(CultureInfo.InvariantCulture, $"committer T <t@example.invalid> {1_700_000_000 + (mark * 60)} +0000\n")
                .Append("data 1\nc\n");
            for (var index = 0; index < parents.Length; index++)
            {
                stream.Append(CultureInfo.InvariantCulture, $"{(index == 0 ? "from" : "merge")} :{parents[index]}\n");
            }

            return mark;
        }

        var root = Commit("main");
        var sides = Enumerable.Range(0, branches).Select(number => Commit($"old{number}", root)).ToList();
        var tip = root;
        foreach (var side in sides)
        {
            tip = Commit("main", tip, side);
        }

        for (var number = 0; number < newerCommits; number++)
        {
            tip = Commit("main", tip);
        }

        var repo = new TempRepo();
        repo.Runner.RunAsync(repo.RepoPath, ["fast-import", "--quiet"], new GitOptions { StandardInput = stream.ToString() })
            .GetAwaiter().GetResult();
        return repo;
    }

    [Fact]
    public async Task OpenedRepository_ShowsItsCommits()
    {
        using var repo = HistoryRepo.Create(3);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 3);

            var history = new HistoryView(driver);
            await driver.WaitForAsync(() => history.Rows.Count == 3, () => history.Place);
            for (var index = 0; index < 3; index++)
            {
                Assert.Contains(HistoryRepo.Subject(3 - index), HistoryView.TextsOf(history.Rows[index]));
            }

            Assert.False(driver.ViewModel.IsInBackground);
        });
    }

    [Fact]
    public async Task TabSwitchAndBack_KeepsThePlaceAndTheSelectedCommit()
    {
        using var first = HistoryRepo.Create(CommitCount);
        using var second = HistoryRepo.Create(CommitCount);
        await app.RunAsync(async driver =>
        {
            var firstTab = await driver.OpenAsync(first, CommitCount);
            var secondTab = await driver.OpenAsync(second, CommitCount);
            driver.Press(PhysicalKey.Tab, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => driver.ViewModel.ActiveTab == firstTab);
            var history = new HistoryView(driver);
            await history.GoToAPlaceAwayFromTheSelectionAsync();
            var before = history.Place;

            driver.Press(PhysicalKey.Tab, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => driver.ViewModel.ActiveTab == secondTab && history.Place != before, () => history.Place);
            driver.Press(PhysicalKey.Tab, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => driver.ViewModel.ActiveTab == firstTab);

            await driver.WaitForAsync(() => history.Place == before, () => $"{history.Place}, before: {before}");
        });
    }

    [Fact]
    public async Task EscapeInTheSearch_ReturnsToTheOldPlace()
    {
        using var repo = HistoryRepo.Create(CommitCount);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, CommitCount);
            var history = new HistoryView(driver);
            await history.GoToAPlaceAwayFromTheSelectionAsync();
            var before = history.Place;

            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            Assert.True(driver.Find<TextBox>("SearchBox").IsFocused);
            driver.Window.KeyTextInput(HistoryRepo.Subject(7));
            await driver.WaitForAsync(() => tab.HistorySummary == "Found 1", () => tab.HistorySummary);
            Assert.Equal(HistoryRepo.Subject(7), HistoryView.Subject(Assert.Single(history.Rows)));

            driver.Press(PhysicalKey.Escape);

            await driver.WaitForAsync(() => history.Place == before, () => $"{history.Place}, before: {before}");
        });
    }

    [Fact]
    public async Task ScrollDuringTheFirstLoad_StaysAfterTheLoadSelectsHead()
    {
        // More than one batch of rows, so the list shows rows while the load still runs.
        using var repo = HistoryRepo.Create(600);
        var gate = new TaskCompletionSource();
        await app.RunAsync(async driver =>
        {
            driver.ViewModel.Tabs.CollectionChanged += (_, change) =>
            {
                foreach (var added in change.NewItems?.OfType<RepoTabViewModel>() ?? [])
                {
                    added.HistoryBatchGateForTests = (_, token) => gate.Task.WaitAsync(token);
                }
            };
            await driver.ViewModel.OpenRepositoryAsync(repo.RepoPath);
            var tab = driver.Tab;
            tab.Health.HealthSuggestionDismissed = true;
            var history = new HistoryView(driver);
            await driver.WaitForAsync(() => history.Rows.Count > 0, () => tab.HistorySummary);
            var point = WindowDriver.CenterOf(driver.Find<ListBox>("HistoryList"));
            driver.Window.MouseWheel(point, new Vector(0, -20));
            await driver.WaitForAsync(() => history.IndexOf(history.Rows[0]) > 0, () => history.Place);
            var top = HistoryView.Subject(history.Rows[0]);

            gate.SetResult();
            await driver.WaitForAsync(
                () => tab.FirstLoad.IsCompleted && tab.CommitDetails.SelectedCommit is not null,
                () => tab.HistorySummary);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(HistoryRepo.Subject(600), tab.CommitDetails.SelectedCommit!.Subject);
            Assert.Equal(top, HistoryView.Subject(history.Rows[0]));
        });
    }

    [Fact]
    public async Task PageDown_ReusesTheRowViews_AndShowsTheRightText()
    {
        using var repo = HistoryRepo.Create(CommitCount);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, CommitCount);
            var history = new HistoryView(driver);
            // The first pages create the views of the rows in view and of the buffer around them.
            await history.PageDownAsync(pages: 2);
            var views = history.Rows.Select(HistoryView.ViewOf).ToHashSet();

            var newViews = 0;
            for (var page = 0; page < 6; page++)
            {
                await history.PageDownAsync(pages: 1);

                foreach (var row in history.Rows)
                {
                    newViews += views.Add(HistoryView.ViewOf(row)) ? 1 : 0;
                    var number = CommitCount - history.IndexOf(row);
                    var texts = HistoryView.TextsOf(row);
                    Assert.Contains(HistoryRepo.Subject(number), texts);
                    Assert.Contains($"Author {number}", texts);
                }
            }

            Assert.True(newViews <= 2, $"Six pages created {newViews} new row views. {history.Rows.Count} rows are in view.");
        });
    }

    [Fact]
    public async Task HistoryMinimum_UsesTallestRealizedRow()
    {
        using var repo = HistoryRepo.Create(10);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 10);
            var window = driver.Window;
            var history = new HistoryView(driver);
            await driver.WaitForAsync(() => history.Rows.Count >= 3, () => history.Place);
            var list = driver.Find<ListBox>("HistoryList");
            var historyGrid = driver.Find<Grid>("HistoryGrid");
            var mainContent = driver.Find<Grid>("MainContentGrid");
            var first = history.Rows[0];
            var taller = history.Rows[1];
            taller.MinHeight = first.Bounds.Height + 30;
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            window.UpdateLayout();

            var chrome = list.TranslatePoint(default, historyGrid)!.Value.Y;
            Assert.True(taller.Bounds.Height > first.Bounds.Height + 10);
            Assert.True(
                mainContent.RowDefinitions[0].MinHeight >= chrome + taller.Bounds.Height - 0.5,
                $"History minimum {mainContent.RowDefinitions[0].MinHeight} does not fit "
                    + $"chrome {chrome} and taller row {taller.Bounds.Height}.");
        });
    }

    [Fact]
    public async Task HistoryScrolledHalfRow_WhenSqueezed_KeepsOneCommitRowVisible()
    {
        using var repo = HistoryRepo.Create(30);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 30);
            var window = driver.Window;
            var history = new HistoryView(driver);
            var list = driver.Find<ListBox>("HistoryList");
            var mainContent = driver.Find<Grid>("MainContentGrid");
            var historyGrid = driver.Find<Grid>("HistoryGrid");
            await driver.WaitForAsync(() => history.Rows.Count >= 3, () => history.Place);
            var rowHeight = history.Rows[0].Bounds.Height;
            Assert.NotNull(list.Scroll);
            list.Scroll.Offset = new Vector(0, rowHeight * 1.5);
            window.UpdateLayout();
            await driver.WaitForAsync(
                () => history.Rows[0].TranslatePoint(default, list) is { } top && top.Y < -1,
                () => history.Place);

            mainContent.RowDefinitions[2].Height = new GridLength(2000);
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            window.UpdateLayout();
            var chrome = list.TranslatePoint(default, historyGrid)!.Value.Y;
            Assert.True(historyGrid.Bounds.Height <= chrome + rowHeight + 2,
                $"History height {historyGrid.Bounds.Height} is above chrome {chrome} and row {rowHeight}.");
            Assert.Contains(history.Rows, row => row.TranslatePoint(default, list) is { } top
                && top.Y >= -0.5 && top.Y + row.Bounds.Height <= list.Bounds.Height + 0.5);

            // A later scroll at the bound is not repeatedly snapped by layout updates.
            list.Scroll.Offset = new Vector(0, rowHeight * 1.5);
            window.UpdateLayout();
            Assert.True(history.Rows[0].TranslatePoint(default, list)!.Value.Y < -1, history.Place);
        });
    }

    [Fact]
    public async Task HistoryScrolledHalfRow_DragToMinimum_AlignsAfterDrag()
    {
        using var repo = HistoryRepo.Create(30);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 30);
            var window = driver.Window;
            window.Width = 1400;
            window.Height = 1000;
            var history = new HistoryView(driver);
            var list = driver.Find<ListBox>("HistoryList");
            var splitter = driver.Find<GridSplitter>("HistoryDetailsSplitter");
            await driver.WaitForAsync(() => history.Rows.Count >= 3, () => history.Place);
            // A late resize moves the splitter away from the pointer. The late first selection scrolls the list to the top.
            await driver.WaitForAsync(
                () => window.ClientSize == new Size(1400, 1000) && driver.Tab.CommitDetails.SelectedCommit is not null,
                () => $"{window.ClientSize}, {history.Place}");
            window.UpdateLayout();
            var rowHeight = history.Rows[0].Bounds.Height;
            Assert.NotNull(list.Scroll);
            list.Scroll.Offset = new Vector(0, rowHeight * 1.5);
            window.UpdateLayout();
            await driver.WaitForAsync(
                () => history.Rows[0].TranslatePoint(default, list) is { } top && top.Y < -1,
                () => history.Place);

            var point = WindowDriver.CenterOf(splitter);
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            for (var step = 1; step <= 20; step++)
            {
                window.MouseMove(point + new Point(0, -25 * step), RawInputModifiers.LeftMouseButton);
            }

            Assert.True(list.Bounds.Height < rowHeight * 2, $"The drag left the list {list.Bounds.Height} high.");
            Assert.True(history.Rows[0].TranslatePoint(default, list)!.Value.Y < -1, history.Place);
            window.MouseUp(point + new Point(0, -500), MouseButton.Left);
            window.UpdateLayout();
            await driver.WaitForAsync(
                () => history.Rows.Any(row => row.TranslatePoint(default, list) is { } top
                    && top.Y >= -0.5 && top.Y + row.Bounds.Height <= list.Bounds.Height + 0.5),
                () => history.Place);
        });
    }

    [Fact]
    public async Task HistoryScrolledOneRow_WhenSqueezed_KeepsOneCommitRowVisible()
    {
        using var repo = HistoryRepo.Create(30);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 30);
            var window = driver.Window;
            var history = new HistoryView(driver);
            var list = driver.Find<ListBox>("HistoryList");
            var mainContent = driver.Find<Grid>("MainContentGrid");
            var historyGrid = driver.Find<Grid>("HistoryGrid");
            await driver.WaitForAsync(() => history.Rows.Count >= 3, () => history.Place);
            var rowHeight = history.Rows[0].Bounds.Height;
            Assert.NotNull(list.Scroll);
            list.Scroll.Offset = new Vector(0, rowHeight);
            window.UpdateLayout();
            await driver.WaitForAsync(() => history.IndexOf(history.Rows[0]) >= 1, () => history.Place);

            mainContent.RowDefinitions[2].Height = new GridLength(2000);
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            window.UpdateLayout();
            var chrome = list.TranslatePoint(default, historyGrid)!.Value.Y;
            Assert.True(historyGrid.Bounds.Height <= chrome + rowHeight + 2,
                $"History height {historyGrid.Bounds.Height} is above chrome {chrome} and row {rowHeight}.");
            Assert.True(history.IndexOf(history.Rows[0]) >= 1, history.Place);
            await driver.WaitForAsync(
                () => history.Rows.Any(row => row.TranslatePoint(default, list) is { } top
                    && top.Y >= -0.5 && top.Y + row.Bounds.Height <= list.Bounds.Height + 0.5),
                () => history.Place);
        });
    }

    [Fact]
    public async Task HistoryAtMinimumWindowSize_KeepsOneCommitRowVisible()
    {
        using var repo = HistoryRepo.Create(10);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 10);
            var window = driver.Window;
            window.Width = 1400;
            window.Height = 860;
            await driver.WaitForAsync(() => window.ClientSize.Width == 1400 && window.ClientSize.Height == 860,
                () => $"{window.ClientSize}");
            Assert.Equal(LayoutMode.Bottom, driver.ViewModel.Layout);
            Layout();

            var historyGrid = driver.Find<Grid>("HistoryGrid");
            var list = driver.Find<ListBox>("HistoryList");
            var history = new HistoryView(driver);
            await driver.WaitForAsync(() => history.Rows.Count >= 3, () => history.Place);
            var rowHeight = history.Rows[0].Bounds.Height;
            Assert.True(rowHeight > 0, "The first history row has no height.");
            var heightBefore = historyGrid.Bounds.Height;

            // Squeeze the history the way the minimum window size does it. The layout clamp then
            // decides how much of the height the details pane may take.
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await driver.WaitForAsync(
                () => window.ClientSize.Width == window.MinWidth && window.ClientSize.Height == window.MinHeight,
                () => $"{window.ClientSize}, min {window.MinWidth}x{window.MinHeight}");
            Layout();
            await driver.WaitForAsync(
                () => historyGrid.Bounds.Height < heightBefore - 100,
                () => $"history height {historyGrid.Bounds.Height}, before {heightBefore}");

            var fullyVisible = history.Rows.Count(row =>
                row.TranslatePoint(default, list) is { } top
                && top.Y >= -0.5
                && top.Y + row.Bounds.Height <= list.Bounds.Height + 0.5);
            Assert.True(
                fullyVisible >= 1,
                $"No history row is fully visible at the minimum window size ({fullyVisible} fully visible). "
                    + $"History height {historyGrid.Bounds.Height}, list height {list.Bounds.Height}, row height {rowHeight}, "
                    + $"chrome {list.TranslatePoint(default, historyGrid)?.Y}, window {window.ClientSize}.");
            Assert.True(
                list.Bounds.Height >= rowHeight - 0.5,
                $"The list viewport {list.Bounds.Height} fits no full row of {rowHeight}.");

            // Growing the window again gives the height back to the star history row.
            var squeezedHeight = historyGrid.Bounds.Height;
            window.Width = 1400;
            window.Height = 860;
            await driver.WaitForAsync(() => window.ClientSize.Width == 1400 && window.ClientSize.Height == 860,
                () => $"{window.ClientSize}");
            Layout();
            await driver.WaitForAsync(
                () => historyGrid.Bounds.Height > squeezedHeight + 100,
                () => $"history height {historyGrid.Bounds.Height}, squeezed {squeezedHeight}");

            void Layout()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        });
    }

    [Fact]
    public async Task HistorySplitterDragUp_DetailsGrowUntilHistoryKeepsOneRow()
    {
        using var repo = HistoryRepo.Create(10);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 10);
            var window = driver.Window;
            window.Width = 1400;
            window.Height = 1000;
            await driver.WaitForAsync(() => window.ClientSize.Width == 1400 && window.ClientSize.Height == 1000,
                () => $"{window.ClientSize}");
            Assert.Equal(LayoutMode.Bottom, driver.ViewModel.Layout);
            Layout();

            var mainContent = driver.Find<Grid>("MainContentGrid");
            var historyGrid = driver.Find<Grid>("HistoryGrid");
            var list = driver.Find<ListBox>("HistoryList");
            var splitter = driver.Find<GridSplitter>("HistoryDetailsSplitter");
            var details = driver.Find<Border>("DetailsBorder");
            var history = new HistoryView(driver);
            await driver.WaitForAsync(() => history.Rows.Count >= 3, () => history.Place);
            var detailsBefore = details.Bounds.Height;

            var point = WindowDriver.CenterOf(splitter);
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            for (var step = 1; step <= 20; step++)
            {
                window.MouseMove(point + new Point(0, -25 * step), RawInputModifiers.LeftMouseButton);
            }

            window.MouseUp(point + new Point(0, -500), MouseButton.Left);
            Layout();

            await driver.WaitForAsync(
                () => details.Bounds.Height > detailsBefore + 100,
                () => $"details height {details.Bounds.Height}, before {detailsBefore}");

            var available = mainContent.Bounds.Height;
            var rowHeight = history.Rows[0].Bounds.Height;
            var chrome = list.TranslatePoint(default, historyGrid)?.Y ?? 0;
            var fullyVisible = history.Rows.Count(row =>
                row.TranslatePoint(default, list) is { } top
                && top.Y >= -0.5
                && top.Y + row.Bounds.Height <= list.Bounds.Height + 0.5);
            Assert.True(
                details.Bounds.Height > (available * 0.45) + 20,
                $"The details pane stopped at {details.Bounds.Height} of {available} instead of growing "
                    + $"to the history minimum. History height {historyGrid.Bounds.Height}, chrome {chrome}, row height {rowHeight}.");
            Assert.True(
                historyGrid.Bounds.Height <= chrome + rowHeight + 2,
                $"History height {historyGrid.Bounds.Height} is above the one-row minimum "
                    + $"({chrome} chrome + {rowHeight}). Details height {details.Bounds.Height} of {available}.");
            Assert.True(
                fullyVisible >= 1,
                $"No history row is fully visible ({fullyVisible} fully visible). History height {historyGrid.Bounds.Height}, "
                    + $"list height {list.Bounds.Height}, row height {rowHeight}.");

            void Layout()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        });
    }

    [Fact]
    public async Task HistoryOversizedDetailsHeight_AtMinimumWindow_KeepsOneCommitRowVisible()
    {
        using var repo = HistoryRepo.Create(10);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 10);
            var window = driver.Window;
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await driver.WaitForAsync(
                () => window.ClientSize.Width == window.MinWidth && window.ClientSize.Height == window.MinHeight,
                () => $"{window.ClientSize}, min {window.MinWidth}x{window.MinHeight}");
            Assert.Equal(LayoutMode.Bottom, driver.ViewModel.Layout);
            Layout();

            var mainContent = driver.Find<Grid>("MainContentGrid");
            var historyGrid = driver.Find<Grid>("HistoryGrid");
            var list = driver.Find<ListBox>("HistoryList");
            var details = driver.Find<Border>("DetailsBorder");
            var history = new HistoryView(driver);
            await driver.WaitForAsync(() => history.Rows.Count >= 1, () => history.Place);
            var rowHeight = history.Rows[0].Bounds.Height;

            // A large saved details height lands here on the next start: ApplyLayout puts it on
            // row 2 as an absolute height. Settings cannot be injected after startup, so set the
            // row the same way (as DiffHeaderHeightWindowTests sets a column width) and let the
            // real layout clamp cut it back. A headless drag down does not move this splitter.
            mainContent.RowDefinitions[2].Height = new GridLength(800);
            Layout();

            var fullyVisible = history.Rows.Count(row =>
                row.TranslatePoint(default, list) is { } top
                && top.Y >= -0.5
                && top.Y + row.Bounds.Height <= list.Bounds.Height + 0.5);
            Assert.True(
                fullyVisible >= 1,
                $"No history row is fully visible at the minimum window size with an oversized details height ({fullyVisible} fully visible). "
                    + $"History height {historyGrid.Bounds.Height}, list height {list.Bounds.Height}, row height {rowHeight}, "
                    + $"details height {details.Bounds.Height}, window {window.ClientSize}.");
            var chrome = list.TranslatePoint(default, historyGrid)?.Y ?? 0;
            Assert.True(
                Math.Abs(historyGrid.Bounds.Height - (chrome + rowHeight)) <= 2,
                $"History height {historyGrid.Bounds.Height} is not the computed minimum "
                    + $"({chrome} chrome + {rowHeight}). Details height {details.Bounds.Height}.");

            void Layout()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        });
    }
}
