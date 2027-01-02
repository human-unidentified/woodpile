using System.Collections;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class HistoryFilterWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task FilterPanel_OpensFocusedWithTooltipsAndClosesWithEscape()
    {
        using var repo = CreateRepo(
            ("Alice", Today.AddDays(-2), "Initial commit"),
            ("Bob", Today.AddDays(-1), "Add docs"),
            ("Alice", Today, "Fix login"));
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 3);
            var (button, flyout, panel) = await OpenFilterPanelAsync(driver);
            var tab = driver.Tab;

            var search = panel.FindControl<TextBox>("AuthorSearchBox")!;
            Assert.True(search.IsFocused);
            Assert.Equal("Filter authors by name", Avalonia.Automation.AutomationProperties.GetName(search));
            Assert.Equal("e.g. Alex Morgan", search.PlaceholderText);
            Assert.NotNull(ToolTip.GetTip(search));
            var preset = panel.FindControl<ComboBox>("DatePresetBox")!;
            Assert.Equal("Author date range", Avalonia.Automation.AutomationProperties.GetName(preset));
            Assert.NotNull(ToolTip.GetTip(preset));
            var from = panel.FindControl<CalendarDatePicker>("FilterFromPicker")!;
            var to = panel.FindControl<CalendarDatePicker>("FilterToPicker")!;
            Assert.NotNull(ToolTip.GetTip(from));
            Assert.NotNull(ToolTip.GetTip(to));
            Assert.Equal("From author date", Avalonia.Automation.AutomationProperties.GetName(from));
            Assert.Equal("To author date", Avalonia.Automation.AutomationProperties.GetName(to));

            await driver.WaitForAsync(() => panel.GetVisualDescendants().OfType<CheckBox>().Count() == 2);
            var names = panel.GetVisualDescendants().OfType<CheckBox>()
                .Select(box => ((HistoryFilterAuthor)box.DataContext!).Name)
                .ToArray();
            Assert.Equal(["Alice", "Bob"], names);
            foreach (var box in panel.GetVisualDescendants().OfType<CheckBox>())
            {
                Assert.NotNull(ToolTip.GetTip(box));
                Assert.False(string.IsNullOrEmpty(Avalonia.Automation.AutomationProperties.GetName(box)));
                Assert.Contains(box.GetVisualDescendants().OfType<TextBlock>(), text => text.Text is "Alice" or "Bob");
            }

            Assert.Equal("History filter", Avalonia.Automation.AutomationProperties.GetName(button));
            Assert.NotNull(ToolTip.GetTip(button));
            Assert.Equal("Filter", tab.FilterButtonText);

            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);
            await driver.WaitForAsync(() => button.IsFocused);
        });
    }

    [Fact]
    public async Task HistoryView_ClickHandlesPartiallyClippedTopRow()
    {
        var commits = Enumerable.Range(1, 20)
            .Select(number => ("Alice", Today.AddDays(-(20 - number)), $"Commit {number:000}"))
            .ToArray();
        using var repo = CreateRepo(commits);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 20);
            var history = new HistoryView(driver);
            var list = driver.Find<ListBox>("HistoryList");
            await driver.WaitForAsync(() => history.Rows.Count >= 3 && list.Scroll is not null, () => history.Place);
            var rowHeight = history.Rows[0].Bounds.Height;
            list.Scroll!.Offset = new Vector(0, rowHeight * 1.7);
            driver.Window.UpdateLayout();
            await driver.WaitForAsync(
                () => history.Rows.Count > 0
                    && history.Rows[0].TranslatePoint(default, list) is { } point
                    && point.Y < -rowHeight * 0.6,
                () => history.Place);
            var clipped = history.Rows[0];
            var clippedRow = (HistoryRow)clipped.DataContext!;
            var center = clipped.TranslatePoint(new Point(clipped.Bounds.Width / 2, clipped.Bounds.Height / 2), list)!.Value;
            Assert.True(center.Y < -0.5, $"Expected the clipped row center above the list, got {center.Y:0.0}.");
            Assert.DoesNotContain(clipped, history.FullyVisibleRows);
            Assert.All(history.FullyVisibleRows, row =>
            {
                var top = row.TranslatePoint(default, list)!.Value.Y;
                Assert.InRange(top + (row.Bounds.Height / 2), 0, list.Bounds.Height);
            });

            history.Click(clipped);
            await driver.WaitForAsync(
                () => tab.CommitDetails.SelectedCommit?.Sha == clippedRow.Sha,
                () => tab.CommitDetails.SelectedCommit?.Subject ?? "nothing");
        });
    }

    [Fact]
    public async Task AuthorFilter_ShowsOnlyMatchingRowsWithoutGraph_AndClearRestoresFullHistory()
    {
        using var repo = CreateRepo(
            ("Alice", Today.AddDays(-2), "Initial commit"),
            ("Bob", Today.AddDays(-1), "Add docs"),
            ("Alice", Today, "Fix login"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var history = new HistoryView(driver);
            await driver.WaitForAsync(() => history.Rows.Count == 3, () => history.Place);
            var selectedBefore = tab.CommitDetails.SelectedCommit?.Sha;
            Assert.NotNull(selectedBefore);

            var (_, flyout, panel) = await OpenFilterPanelAsync(driver);
            await driver.WaitForAsync(() => panel.GetVisualDescendants().OfType<CheckBox>().Any());
            var alice = panel.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => ((HistoryFilterAuthor)box.DataContext!).Name == "Alice");
            alice.Focus();
            driver.Press(PhysicalKey.Space);

            await driver.WaitForAsync(() => tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 2);
            var rows = ((IList)tab.HistoryItems!).Cast<HistoryRow>().ToList();
            Assert.Equal(["Fix login", "Initial commit"], rows.Select(row => row.Subject));
            Assert.All(rows, row => Assert.Null(row.Graph));
            Assert.Equal("2 commits", tab.HistorySummary);
            Assert.Equal("Filter: Alice", tab.FilterSummary);
            Assert.Equal("Filter (1)", tab.FilterButtonText);
            Assert.True(driver.Find<Button>("HistoryClearFilterButton").IsVisible);
            Assert.True(flyout.IsOpen);
            // The selected commit is still present and stays selected.
            Assert.Equal(selectedBefore, tab.CommitDetails.SelectedCommit?.Sha);

            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);
            var clear = driver.Find<Button>("HistoryClearFilterButton");
            WindowDriver.Click(clear);
            await driver.WaitForAsync(() => !tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 3);
            var restored = ((IList)tab.HistoryItems!).Cast<HistoryRow>().ToList();
            Assert.Equal(3, restored.Count);
            Assert.All(restored, row => Assert.NotNull(row.Graph));
            Assert.Equal("3 commits", tab.HistorySummary);
            Assert.Equal(string.Empty, tab.FilterSummary);
            Assert.Equal("Filter", tab.FilterButtonText);
            Assert.Equal(selectedBefore, tab.CommitDetails.SelectedCommit?.Sha);
            Assert.False(clear.IsVisible);
        });
    }

    [Fact]
    public async Task FilterAndSearch_CombineWithAnd_AndClearingEachKeepsTheOther()
    {
        using var repo = CreateRepo(
            ("Alice", Today.AddDays(-3), "Fix logout"),
            ("Alice", Today.AddDays(-2), "Fix login"),
            ("Bob", Today.AddDays(-1), "Fix login for admin"),
            ("Carol", Today, "Update docs"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 4);
            var (_, flyout, panel) = await OpenFilterPanelAsync(driver);
            await driver.WaitForAsync(() => panel.GetVisualDescendants().OfType<CheckBox>().Any());
            var alice = panel.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => ((HistoryFilterAuthor)box.DataContext!).Name == "Alice");
            alice.Focus();
            driver.Press(PhysicalKey.Space);
            await driver.WaitForAsync(() => tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 2);
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);

            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            driver.Window.KeyTextInput("login");
            await driver.WaitForAsync(() => tab.IsSearchActive && tab.HistorySummary == "Found 1", () => tab.HistorySummary);
            var combined = ((IList)tab.HistoryItems!).Cast<HistoryRow>().Single();
            Assert.Equal("Fix login", combined.Subject);
            Assert.Null(combined.Graph);

            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !tab.IsSearchActive && tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 2,
                () => $"{tab.IsSearchActive}, {tab.HasActiveFilter}, {tab.HistoryItems?.Count}, {tab.HistorySummary}");
            Assert.Equal("2 commits", tab.HistorySummary);

            ((RepoTabViewModel)tab).ClearHistoryFilter();
            await driver.WaitForAsync(() => !tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 4);
            Assert.Equal("4 commits", tab.HistorySummary);
        });
    }

    [Fact]
    public async Task FilterChangedWhileSearchIsActive_IntersectsExistingMatches_AndClearingFilterKeepsSearch()
    {
        using var repo = CreateRepo(
            ("Alice", Today.AddDays(-3), "Fix logout"),
            ("Alice", Today.AddDays(-2), "Fix login"),
            ("Bob", Today.AddDays(-1), "Fix login for admin"),
            ("Carol", Today, "Update docs"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 4);
            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            driver.Window.KeyTextInput("fix");
            await driver.WaitForAsync(() => tab.IsSearchActive && tab.HistorySummary == "Found 3", () => tab.HistorySummary);

            var (_, flyout, panel) = await OpenFilterPanelAsync(driver);
            await driver.WaitForAsync(() => panel.GetVisualDescendants().OfType<CheckBox>().Any());
            var alice = panel.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => ((HistoryFilterAuthor)box.DataContext!).Name == "Alice");
            alice.Focus();
            driver.Press(PhysicalKey.Space);
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.IsSearchActive && ((IList)tab.HistoryItems!).Count == 2,
                () => $"{tab.HistorySummary}; {tab.FilterSummary}");
            Assert.Equal("Found 2", tab.HistorySummary);
            Assert.All(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => Assert.Equal("Alice", row.Author));
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);

            var clear = driver.Find<Button>("HistoryClearFilterButton");
            WindowDriver.Click(clear);
            await driver.WaitForAsync(() => !tab.HasActiveFilter && tab.IsSearchActive && tab.HistorySummary == "Found 3",
                () => $"{tab.HistorySummary}; {tab.FilterSummary}");
            Assert.Equal(3, ((IList)tab.HistoryItems!).Count);
        });
    }

    [Fact]
    public async Task FilterAndSearch_SurviveHistoryReload_WithSelectedCommit()
    {
        using var repo = CreateRepo(
            ("Alice", Today.AddDays(-3), "Fix logout"),
            ("Alice", Today.AddDays(-2), "Fix login"),
            ("Bob", Today.AddDays(-1), "Fix login for admin"),
            ("Carol", Today, "Update docs"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 4);
            var (_, flyout, panel) = await OpenFilterPanelAsync(driver);
            await driver.WaitForAsync(() => panel.GetVisualDescendants().OfType<CheckBox>().Any());
            var alice = panel.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => ((HistoryFilterAuthor)box.DataContext!).Name == "Alice");
            alice.Focus();
            driver.Press(PhysicalKey.Space);
            await driver.WaitForAsync(() => tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 2);
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);
            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            driver.Window.KeyTextInput("login");
            await driver.WaitForAsync(() => tab.IsSearchActive && tab.HistorySummary == "Found 1");
            var row = ((IList)tab.HistoryItems!).Cast<HistoryRow>().Single();
            var history = new HistoryView(driver);
            history.Click(history.FullyVisibleRows.Single(item => ((HistoryRow)item.DataContext!).Sha == row.Sha));
            await driver.WaitForAsync(() => tab.CommitDetails.SelectedCommit?.Sha == row.Sha);

            await tab.LoadHistoryAsync();
            await driver.WaitForAsync(
                () => tab.HasActiveFilter && tab.IsSearchActive && tab.HistorySummary == "Found 1"
                    && tab.CommitDetails.SelectedCommit?.Sha == row.Sha && ((IList)tab.HistoryItems!).Count == 1,
                () => $"{tab.HistorySummary}; {tab.FilterSummary}; selected {tab.CommitDetails.SelectedCommit?.Subject}");
            var reloaded = ((IList)tab.HistoryItems!).Cast<HistoryRow>().Single();
            Assert.Equal("Fix login", reloaded.Subject);
            Assert.Null(reloaded.Graph);
        });
    }

    [Fact]
    public async Task AuthorThatDisappearsAfterReload_StaysInFilter_AndFindsNothingUntilCleared()
    {
        using var repo = new TempRepo();
        repo.Run("config", "user.name", "Bob");
        repo.Run("config", "user.email", "bob@example.invalid");
        repo.WriteFile("a.txt", "root");
        repo.Commit("Bob root");
        repo.Branch("bob-only");
        repo.Run("config", "user.name", "Alice");
        repo.Run("config", "user.email", "alice@example.invalid");
        repo.WriteFile("a.txt", "main");
        repo.Commit("Alice main");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var (_, flyout, panel) = await OpenFilterPanelAsync(driver);
            await driver.WaitForAsync(() => panel.GetVisualDescendants().OfType<CheckBox>().Any());
            var alice = panel.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => ((HistoryFilterAuthor)box.DataContext!).Name == "Alice");
            alice.Focus();
            driver.Press(PhysicalKey.Space);
            await driver.WaitForAsync(() => tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 1);
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);

            repo.Checkout("bob-only");
            await tab.LoadHistoryAsync();
            await driver.WaitForAsync(
                () => tab.HasActiveFilter && tab.HistoryItems?.Count == 0 && tab.HistorySummary == "0 commits",
                () => $"{tab.HistorySummary}; {tab.FilterSummary}");
            Assert.Equal("Filter: Alice", tab.FilterSummary);
            Assert.Equal(["Bob"], tab.FilteredAuthors);
            Assert.True(tab.IsHistoryEmpty);
            Assert.Contains("filter", tab.HistoryEmptyMessage, StringComparison.OrdinalIgnoreCase);

            tab.ClearHistoryFilter();
            await driver.WaitForAsync(() => !tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 1);
            Assert.Equal("1 commit", tab.HistorySummary);
            Assert.Equal("Bob root", ((IList)tab.HistoryItems!).Cast<HistoryRow>().Single().Subject);
        });
    }

    [Fact]
    public async Task DatePresetAndCustomRange_FilterByLocalInclusiveAuthorDays()
    {
        using var repo = CreateRepo(
            ("Alice", Today.AddDays(-10), "Old commit"),
            ("Bob", Today.AddDays(-1), "Yesterday commit"),
            ("Carol", Today, "Today commit"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var (_, flyout, panel) = await OpenFilterPanelAsync(driver);
            var preset = panel.FindControl<ComboBox>("DatePresetBox")!;
            preset.SelectedIndex = 1; // Last 7 days
            await driver.WaitForAsync(() => ((IList)tab.HistoryItems!).Count == 2, () => $"{tab.HistorySummary}, {tab.FilterSummary}");
            var rows = ((IList)tab.HistoryItems!).Cast<HistoryRow>().Select(row => row.Subject).ToList();
            Assert.Equal(["Today commit", "Yesterday commit"], rows);
            Assert.Equal("2 commits", tab.HistorySummary);
            Assert.Equal("Filter: Last 7 days", tab.FilterSummary);
            Assert.Equal("Filter (1)", tab.FilterButtonText);
            Assert.False(tab.IsFilterDateRangeInvalid);
            Assert.True(flyout.IsOpen);

            // Switch to a custom range that includes both boundary days and excludes the day after To.
            var from = panel.FindControl<CalendarDatePicker>("FilterFromPicker")!;
            var to = panel.FindControl<CalendarDatePicker>("FilterToPicker")!;
            var customFrom = Today.AddDays(-10);
            var customTo = Today.AddDays(-1);
            from.SelectedDate = customFrom.ToDateTime(TimeOnly.MinValue);
            to.SelectedDate = customTo.ToDateTime(TimeOnly.MinValue);
            await driver.WaitForAsync(
                () => ((IList)tab.HistoryItems!).Count == 2
                    && ((IList)tab.HistoryItems!).Cast<HistoryRow>().All(row => row.Subject != "Today commit")
                    && tab.FilterSummary.Contains(customFrom.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                    && tab.FilterSummary.Contains(customTo.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
                () => $"{tab.FilterSummary}; {tab.HistorySummary}; {string.Join(", ", ((IList)tab.HistoryItems!).Cast<HistoryRow>().Select(row => row.Subject))}");
            Assert.Equal(["Yesterday commit", "Old commit"],
                ((IList)tab.HistoryItems!).Cast<HistoryRow>().Select(row => row.Subject));
        });
    }

    [Fact]
    public async Task FilterWithNoMatches_ShowsFilterEmptyState_AndPanelClearRestoresRows()
    {
        using var repo = CreateRepo(
            ("Alice", Today.AddDays(-2), "Initial commit"),
            ("Bob", Today.AddDays(-1), "Add docs"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var (_, flyout, panel) = await OpenFilterPanelAsync(driver);
            var from = panel.FindControl<CalendarDatePicker>("FilterFromPicker")!;
            var to = panel.FindControl<CalendarDatePicker>("FilterToPicker")!;
            from.SelectedDate = new DateTime(2020, 1, 1);
            to.SelectedDate = new DateTime(2020, 1, 2);

            await driver.WaitForAsync(() => tab.IsHistoryEmpty && tab.HasActiveFilter, () => $"{tab.HistorySummary}; {tab.IsHistoryEmpty}");
            Assert.Equal("0 commits", tab.HistorySummary);
            Assert.Contains("filter", tab.HistoryEmptyMessage, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(
                driver.Window.GetVisualDescendants().OfType<TextBlock>(),
                block => block.IsEffectivelyVisible && block.Text == tab.HistoryEmptyMessage);

            var clear = panel.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Clear filter"));
            Assert.True(clear.IsEffectivelyEnabled);
            WindowDriver.ClickAtOnce(clear);
            await driver.WaitForAsync(() => !tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 2);
            Assert.Equal("2 commits", tab.HistorySummary);
            Assert.True(flyout.IsOpen);
            Assert.False(clear.IsEffectivelyEnabled);
        });
    }

    [Fact]
    public async Task Filter_KeepsSelectedCommitAndScrollPlace_WhenBothStillMatch()
    {
        var commits = Enumerable.Range(1, 140)
            .Select(number => (Author: number % 2 == 0 ? "Alice" : "Bob", Date: Today.AddDays(-(140 - number)), Subject: $"Commit {number:000}"))
            .ToArray();
        using var repo = CreateRepo(commits);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 140);
            var history = new HistoryView(driver);
            await history.GoToAPlaceAwayFromTheSelectionAsync();
            var anchor = (HistoryRow)history.Rows[0].DataContext!;
            var top = history.FullyVisibleRows.First(row => ((HistoryRow)row.DataContext!).Author == anchor.Author);
            var topRow = (HistoryRow)top.DataContext!;
            history.Click(top);
            await driver.WaitForAsync(() => tab.CommitDetails.SelectedCommit?.Sha == topRow.Sha);
            var beforePlace = history.Place;

            var (_, flyout, panel) = await OpenFilterPanelAsync(driver);
            await driver.WaitForAsync(() => panel.GetVisualDescendants().OfType<CheckBox>().Any());
            var author = panel.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => ((HistoryFilterAuthor)box.DataContext!).Name == topRow.Author);
            author.Focus();
            driver.Press(PhysicalKey.Space);
            await driver.WaitForAsync(
                () => tab.HasActiveFilter
                    && ((IList)tab.HistoryItems!).Cast<HistoryRow>().All(row => row.Author == topRow.Author)
                    && tab.CommitDetails.SelectedCommit?.Sha == topRow.Sha,
                () => $"{history.Place}; {tab.HistorySummary}");
            await driver.WaitForAsync(() => history.Place == beforePlace, () => $"{history.Place}; before: {beforePlace}");
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);
        });
    }

    [Fact]
    public async Task FilterThatHidesTheSelectedCommit_ClearsSelection_AndClearRestoresIt()
    {
        var commits = Enumerable.Range(1, 140)
            .Select(number => (Author: number % 2 == 0 ? "Alice" : "Bob", Date: Today.AddDays(-(140 - number)), Subject: $"Commit {number:000}"))
            .ToArray();
        using var repo = CreateRepo(commits);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 140);
            var history = new HistoryView(driver);
            await history.GoToAPlaceAwayFromTheSelectionAsync();
            var selected = history.FullyVisibleRows[0];
            var selectedRow = (HistoryRow)selected.DataContext!;
            history.Click(selected);
            await driver.WaitForAsync(() => tab.CommitDetails.SelectedCommit?.Sha == selectedRow.Sha);
            var hiddenAuthor = selectedRow.Author == "Alice" ? "Bob" : "Alice";

            var (_, flyout, panel) = await OpenFilterPanelAsync(driver);
            await driver.WaitForAsync(() => panel.GetVisualDescendants().OfType<CheckBox>().Any());
            var author = panel.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => ((HistoryFilterAuthor)box.DataContext!).Name == hiddenAuthor);
            author.Focus();
            driver.Press(PhysicalKey.Space);
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.CommitDetails.SelectedCommit is null && ((IList)tab.HistoryItems!).Count > 0);
            Assert.DoesNotContain(
                ((IList)tab.HistoryItems!).Cast<HistoryRow>(),
                row => row.Sha == selectedRow.Sha);
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);

            tab.ClearHistoryFilter();
            await driver.WaitForAsync(() => !tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 140 && tab.CommitDetails.SelectedCommit?.Sha == selectedRow.Sha,
                () => $"{tab.CommitDetails.SelectedCommit?.Sha}; {tab.HistorySummary}");
        });
    }

    [Fact]
    public async Task Filter_StaysAcrossScopeSwitchAndHistoryReload_PreservingSelection()
    {
        using var repo = CreateRepo(
            ("Alice", Today.AddDays(-3), "Alice old"),
            ("Bob", Today.AddDays(-2), "Bob middle"),
            ("Alice", Today.AddDays(-1), "Alice recent"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var (_, flyout, panel) = await OpenFilterPanelAsync(driver);
            await driver.WaitForAsync(() => panel.GetVisualDescendants().OfType<CheckBox>().Any());
            var alice = panel.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => ((HistoryFilterAuthor)box.DataContext!).Name == "Alice");
            alice.Focus();
            driver.Press(PhysicalKey.Space);
            await driver.WaitForAsync(() => tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 2);
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);
            var selectedSha = tab.CommitDetails.SelectedCommit?.Sha;
            Assert.NotNull(selectedSha);

            await tab.SetHistoryScopeAsync(true);
            await driver.WaitForAsync(() => tab.ShowAllBranches && tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 2,
                () => $"{tab.ShowAllBranches}; {tab.HistorySummary}");
            Assert.Equal(selectedSha, tab.CommitDetails.SelectedCommit?.Sha);
            Assert.All(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => Assert.Equal("Alice", row.Author));
            Assert.Equal("Filter: Alice", tab.FilterSummary);

            repo.Run("config", "user.name", "Alice");
            repo.Run("config", "user.email", "alice@example.invalid");
            repo.WriteFile("file.txt", "new Alice change");
            repo.Commit("Alice new");
            await tab.LoadHistoryAsync();
            await driver.WaitForAsync(() => tab.HasActiveFilter && ((IList)tab.HistoryItems!).Count == 3,
                () => $"{tab.HistorySummary}; {tab.FilterSummary}");
            Assert.Equal(selectedSha, tab.CommitDetails.SelectedCommit?.Sha);
            Assert.All(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => Assert.Equal("Alice", row.Author));
            Assert.Equal("3 commits", tab.HistorySummary);
        });
    }

    [Fact]
    public async Task ClearingFilterWhileReloadScanIsInFlight_DoesNotReapplyOldFilter()
    {
        using var repo = CreateRepo(
            ("Alice", Today.AddDays(-2), "Alice old"),
            ("Alice", Today.AddDays(-1), "Alice recent"),
            ("Bob", Today, "Bob new"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 2);

            var scanReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.FilterScanGateForTests = async (_, _) =>
            {
                if (scanReached.TrySetResult())
                {
                    await releaseScan.Task;
                }
            };

            var reload = tab.LoadHistoryAsync();
            await driver.WaitForAsync(() => scanReached.Task.IsCompleted, () => $"{tab.HistorySummary}; {tab.FilterSummary}");
            tab.ClearHistoryFilter();
            await driver.WaitForAsync(() => !tab.HasActiveFilter && tab.HistoryItems?.Count == 3 && tab.HistorySummary == "3 commits",
                () => $"{tab.HistorySummary}; {tab.FilterSummary}");

            releaseScan.TrySetResult();
            await reload;
            await driver.WaitForAsync(() => !tab.HasActiveFilter && tab.HistoryItems?.Count == 3 && tab.HistorySummary == "3 commits",
                () => $"{tab.HistorySummary}; {tab.FilterSummary}");
            Assert.Contains(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => row.Author == "Bob");
            tab.FilterScanGateForTests = null;
        });
    }

    [Fact]
    public async Task ChangingFilterWhileReloadScanIsInFlight_AppliesNewFilterNotOld()
    {
        using var repo = CreateRepo(
            ("Alice", Today.AddDays(-2), "Alice old"),
            ("Alice", Today.AddDays(-1), "Alice recent"),
            ("Bob", Today, "Bob new"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 2);

            var scanReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.FilterScanGateForTests = async (_, _) =>
            {
                if (scanReached.TrySetResult())
                {
                    await releaseScan.Task;
                }
            };

            var reload = tab.LoadHistoryAsync();
            await driver.WaitForAsync(() => scanReached.Task.IsCompleted, () => $"{tab.HistorySummary}; {tab.FilterSummary}");
            AuthorItem(tab, "Alice").IsSelected = false;
            AuthorItem(tab, "Bob").IsSelected = true;
            await driver.WaitForAsync(
                () => tab.HasActiveFilter && tab.FilterSummary == "Filter: Bob"
                    && tab.HistoryItems?.Count == 1 && tab.HistorySummary == "1 commit",
                () => $"{tab.HistorySummary}; {tab.FilterSummary}; count {tab.HistoryItems?.Count}");

            releaseScan.TrySetResult();
            await reload;
            await driver.WaitForAsync(
                () => tab.HasActiveFilter && tab.FilterSummary == "Filter: Bob"
                    && tab.HistoryItems?.Count == 1 && tab.HistorySummary == "1 commit",
                () => $"{tab.HistorySummary}; {tab.FilterSummary}; count {tab.HistoryItems?.Count}");
            Assert.All(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => Assert.Equal("Bob", row.Author));
            tab.FilterScanGateForTests = null;
        });
    }

    [Fact]
    public async Task ClearFilter_AfterFileSearchResultsReadyDuringPendingFilterScan_PublishesSearchRows()
    {
        var commits = Enumerable.Range(1, 140)
            .Select(number => (Author: number % 2 == 0 ? "Alice" : "Bob", Date: Today.AddDays(-(140 - number)), Subject: $"Commit {number:000}"))
            .ToArray();
        using var repo = CreateRepo(commits);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 140);
            // The deferred file search then has all results ready at once.
            await PathIndexReadyAsync(driver, tab);
            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            driver.Window.KeyTextInput("file:file.txt");
            await driver.WaitForAsync(
                () => tab.IsSearchActive && tab.HistorySummary == "Found 140" && tab.HistoryItems?.Count == 140,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}");
            tab.SearchText = string.Empty;
            await driver.WaitForAsync(() => !tab.IsSearchActive && tab.HistoryItems?.Count == 140);

            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 70);
            var oldRows = tab.HistoryItems;

            var scanReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.FilterScanGateForTests = async (_, _) =>
            {
                if (scanReached.TrySetResult())
                {
                    await releaseScan.Task;
                }
            };
            AuthorItem(tab, "Bob").IsSelected = true;
            await driver.WaitForAsync(() => scanReached.Task.IsCompleted, () => $"{tab.HistorySummary}; {tab.FilterSummary}");
            var filterScanTask = tab.FilterScanTaskForTests;
            await PathIndexReadyAsync(driver, tab);
            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            driver.Window.KeyTextInput("file:file.txt");
            await driver.WaitForAsync(
                () => tab.IsSearchActive && tab.HasPendingSearchResultsForTests,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; search {tab.IsSearchActive}; pending {tab.HasPendingSearchResultsForTests}");
            Assert.Same(oldRows, tab.HistoryItems);

            tab.ClearHistoryFilter();
            Assert.False(tab.HasActiveFilter);
            Assert.True(tab.IsSearchActive);
            var published = Assert.IsType<SearchResultsSource>(tab.HistoryItems);
            Assert.NotSame(oldRows, published);
            Assert.Equal(140, published.Count);
            Assert.Equal("Found 140", tab.HistorySummary);

            releaseScan.TrySetResult();
            await filterScanTask;
            Assert.False(tab.HasActiveFilter);
            Assert.True(tab.IsSearchActive);
            Assert.Same(published, tab.HistoryItems);
            Assert.Equal(140, published.Count);
            Assert.Equal("Found 140", tab.HistorySummary);
            tab.FilterScanGateForTests = null;
        });
    }

    [Fact]
    public async Task JumpDuringReload_ResolvesTargetInNewHistory_AndKeepsMatchingFilter()
    {
        using var repo = CreateRepo(
            ("Bob", Today.AddDays(-2), "Bob root"),
            ("Alice", Today.AddDays(-1), "Alice target"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            tab.SetRefreshMode(RefreshMode.Paused);
            var targetSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 1);

            var scanReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.FilterScanGateForTests = async (_, _) =>
            {
                if (scanReached.TrySetResult())
                {
                    await releaseScan.Task;
                }
            };
            AuthorItem(tab, "Alice").IsSelected = false;
            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => scanReached.Task.IsCompleted, () => $"{tab.HistorySummary}; {tab.FilterSummary}");

            repo.Run("config", "user.name", "Bob");
            repo.Run("config", "user.email", "bob@example.invalid");
            repo.WriteFile("file.txt", "new bob");
            repo.Commit("Bob new");

            var jump = tab.SelectCommitByShaAsync(targetSha);
            Assert.False(jump.IsCompleted);
            await tab.LoadHistoryAsync();
            await driver.WaitForAsync(
                () => tab.HistoryItems?.Count == 1 && tab.CommitDetails.SelectedCommit?.Sha == targetSha,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; selected {tab.CommitDetails.SelectedCommit?.Sha}");

            releaseScan.TrySetResult();
            await jump;
            await driver.WaitForAsync(
                () => tab.HasActiveFilter && tab.FilterSummary == "Filter: Alice"
                    && tab.HistoryItems?.Count == 1 && tab.CommitDetails.SelectedCommit?.Sha == targetSha
                    && SelectedListSha(driver) == targetSha,
                () => $"{tab.FilterSummary}; count {tab.HistoryItems?.Count}; selected {tab.CommitDetails.SelectedCommit?.Sha}; list {SelectedListSha(driver)}");
            tab.FilterScanGateForTests = null;
        });
    }

    [Fact]
    public async Task DeferredSearchResults_AreNotPublishedAfterQueryChange()
    {
        var commits = Enumerable.Range(1, 140)
            .Select(number => (Author: number % 2 == 0 ? "Alice" : "Bob", Date: Today.AddDays(-(140 - number)), Subject: $"Commit {number:000}"))
            .ToArray();
        using var repo = CreateRepo(commits);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 140);
            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 70);

            var scanReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.FilterScanGateForTests = async (_, _) =>
            {
                if (scanReached.TrySetResult())
                {
                    await releaseScan.Task;
                }
            };
            AuthorItem(tab, "Bob").IsSelected = true;
            await driver.WaitForAsync(() => scanReached.Task.IsCompleted, () => $"{tab.HistorySummary}; {tab.FilterSummary}");
            var filterScanTask = tab.FilterScanTaskForTests;
            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            driver.Window.KeyTextInput("msg:Commit");
            await driver.WaitForAsync(
                () => tab.IsSearchActive && tab.HasPendingSearchResultsForTests,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; pending {tab.HasPendingSearchResultsForTests}");

            var stalePublished = false;
            tab.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(RepoTabViewModel.HistorySummary) or nameof(RepoTabViewModel.HistoryItems)
                    && (tab.HistorySummary == "Found 140" || tab.HistoryItems?.Count == 140))
                {
                    stalePublished = true;
                }
            };
            tab.SearchText = "msg:140";
            releaseScan.TrySetResult();
            await filterScanTask;
            Assert.False(stalePublished);

            await driver.WaitForAsync(
                () => tab.IsSearchActive && tab.HistorySummary == "Found 1" && tab.HistoryItems?.Count == 1,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; text {tab.SearchText}");
            Assert.False(stalePublished);
            tab.FilterScanGateForTests = null;
        });
    }

    [Fact]
    public async Task ClearingSearchDuringFirstFilterScanPending_KeepsRowsSelectionAndScroll()
    {
        var commits = Enumerable.Range(1, 140)
            .Select(number => ("Bob", Today.AddDays(-(140 - number)), $"Commit {number:000}"))
            .ToArray();
        using var repo = CreateRepo(commits);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 140);
            AuthorItem(tab, "Bob").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 140);
            tab.ClearHistoryFilter();
            await driver.WaitForAsync(() => !tab.HasActiveFilter && tab.HistoryItems?.Count == 140);
            var history = new HistoryView(driver);
            await history.PageDownAsync(pages: 2);
            var selectedSha = tab.CommitDetails.SelectedCommit?.Sha;
            var beforePlace = history.Place;
            Assert.NotNull(selectedSha);
            var originalSource = tab.HistoryItems;

            var scanReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.FilterScanGateForTests = async (_, _) =>
            {
                if (scanReached.TrySetResult())
                {
                    await releaseScan.Task;
                }
            };
            AuthorItem(tab, "Bob").IsSelected = true;
            await driver.WaitForAsync(() => scanReached.Task.IsCompleted, () => $"{tab.HistorySummary}; {tab.FilterSummary}");
            var filterScanTask = tab.FilterScanTaskForTests;
            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            driver.Window.KeyTextInput("msg:Commit");
            await driver.WaitForAsync(
                () => tab.IsSearchActive && tab.HasPendingSearchResultsForTests,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; pending {tab.HasPendingSearchResultsForTests}");

            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !tab.IsSearchActive);
            Assert.True(tab.HasActiveFilter);
            Assert.Equal(140, tab.HistoryItems?.Count);
            Assert.Same(originalSource, tab.HistoryItems);
            Assert.Equal(selectedSha, tab.CommitDetails.SelectedCommit?.Sha);
            Assert.Equal(beforePlace, history.Place);

            releaseScan.TrySetResult();
            await filterScanTask;
            await driver.WaitForAsync(
                () => tab.HasActiveFilter && tab.HistoryItems?.Count == 140
                    && tab.CommitDetails.SelectedCommit?.Sha == selectedSha && history.Place == beforePlace,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; selected {tab.CommitDetails.SelectedCommit?.Sha}; {history.Place}; before {beforePlace}");
            Assert.NotSame(originalSource, tab.HistoryItems);
            var filtered = Assert.IsType<SearchResultsSource>(tab.HistoryItems);
            Assert.Equal(140, filtered.Count);
            Assert.All(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => Assert.Null(row.Graph));
            Assert.Equal(beforePlace, history.Place);
            tab.FilterScanGateForTests = null;
        });
    }

    [Fact]
    public async Task OlderJumpReload_DoesNotOverrideNewerJumpToCurrentHistory()
    {
        using var repo = new TempRepo();
        repo.Run("config", "user.name", "Bob");
        repo.Run("config", "user.email", "bob@example.invalid");
        repo.WriteFile("file.txt", "root");
        repo.Commit("Bob root");
        repo.Branch("feature");
        repo.Run("config", "user.name", "Alice");
        repo.Run("config", "user.email", "alice@example.invalid");
        repo.WriteFile("file.txt", "main");
        repo.Commit("Alice main");
        repo.Checkout("feature");
        repo.WriteFile("file.txt", "feature");
        repo.Commit("Feature extra");
        repo.Checkout("main");
        var mainSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var featureSha = repo.Run("rev-parse", "feature").StandardOutput.Trim();

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var firstBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.HistoryBatchGateForTests = async (batch, token) =>
            {
                if (batch == 1)
                {
                    firstBatch.TrySetResult();
                    await releaseBatch.Task.WaitAsync(token);
                }
            };

            var firstJump = tab.SelectCommitByShaAsync(featureSha);
            await driver.WaitForAsync(() => firstBatch.Task.IsCompleted, () => $"{tab.HistorySummary}; {tab.ShowAllBranches}");
            var secondJump = tab.SelectCommitByShaAsync(mainSha);
            await secondJump;
            Assert.Equal(mainSha, tab.CommitDetails.SelectedCommit?.Sha);

            releaseBatch.TrySetResult();
            await firstJump;
            await driver.WaitForAsync(
                () => tab.ShowAllBranches && tab.CommitDetails.SelectedCommit?.Sha == mainSha && SelectedListSha(driver) == mainSha
                    && ((IList)tab.HistoryItems!).Cast<HistoryRow>().Any(row => row.Sha == featureSha),
                () => $"{tab.HistorySummary}; selected {tab.CommitDetails.SelectedCommit?.Sha}; list {SelectedListSha(driver)}");
            Assert.Equal(mainSha, tab.CommitDetails.SelectedCommit?.Sha);
            tab.HistoryBatchGateForTests = null;
        });
    }

    [Fact]
    public async Task JumpDuringReloadAndPendingFilter_SelectsNewlyMatchingCommit()
    {
        using var repo = CreateRepo(
            ("Bob", Today.AddDays(-2), "Bob target"),
            ("Alice", Today.AddDays(-1), "Alice middle"),
            ("Alice", Today, "Alice head"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var bobSha = repo.Run("rev-parse", "HEAD~2").StandardOutput.Trim();
            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 2);

            var filterScanReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFilterScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.FilterScanGateForTests = async (_, _) =>
            {
                if (filterScanReached.TrySetResult())
                {
                    await releaseFilterScan.Task;
                }
            };
            AuthorItem(tab, "Bob").IsSelected = true;
            await driver.WaitForAsync(() => filterScanReached.Task.IsCompleted, () => $"{tab.HistorySummary}; {tab.FilterSummary}");
            var filterScanTask = tab.FilterScanTaskForTests;

            var jump = tab.SelectCommitByShaAsync(bobSha);
            Assert.False(jump.IsCompleted);

            var historyBatchReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseHistoryBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.HistoryBatchGateForTests = async (batch, token) =>
            {
                if (batch == 1)
                {
                    historyBatchReached.TrySetResult();
                    await releaseHistoryBatch.Task.WaitAsync(token);
                }
            };
            var reload = tab.LoadHistoryAsync();
            await driver.WaitForAsync(() => historyBatchReached.Task.IsCompleted, () => $"{tab.HistorySummary}; {tab.FilterSummary}");

            releaseFilterScan.TrySetResult();
            await filterScanTask;
            releaseHistoryBatch.TrySetResult();
            await reload;
            await jump;
            await driver.WaitForAsync(
                () => tab.HasActiveFilter && tab.FilterSummary == "Filter: Alice, Bob"
                    && tab.HistoryItems?.Count == 3 && tab.CommitDetails.SelectedCommit?.Sha == bobSha
                    && SelectedListSha(driver) == bobSha,
                () => $"{tab.FilterSummary}; count {tab.HistoryItems?.Count}; selected {tab.CommitDetails.SelectedCommit?.Sha}; list {SelectedListSha(driver)}");
            tab.FilterScanGateForTests = null;
            tab.HistoryBatchGateForTests = null;
        });
    }

    [Fact]
    public async Task ClearingFilterDuringQueryDebounce_DoesNotExposeOldHiddenMatches()
    {
        var commits = Enumerable.Range(1, 140)
            .Select(number => (Author: number % 2 == 0 ? "Alice" : "Bob", Date: Today.AddDays(-(140 - number)), Subject: $"Commit {number:000}"))
            .ToArray();
        using var repo = CreateRepo(commits);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 140);
            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 70);
            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            driver.Window.KeyTextInput("msg:Commit");
            await driver.WaitForAsync(
                () => tab.IsSearchActive && tab.HasActiveFilter && tab.HistorySummary == "Found 70" && tab.HistoryItems?.Count == 70,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}");

            var staleExposed = false;
            tab.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(RepoTabViewModel.HistorySummary) or nameof(RepoTabViewModel.HistoryItems)
                    && (tab.HistorySummary == "Found 140" || tab.HistoryItems?.Count == 140))
                {
                    staleExposed = true;
                }
            };
            tab.SearchText = "msg:140";
            tab.ClearHistoryFilter();
            Assert.False(tab.HasActiveFilter);
            Assert.True(tab.IsSearchActive);
            Assert.NotEqual("Found 140", tab.HistorySummary);
            Assert.Equal(70, tab.HistoryItems?.Count);
            Assert.All(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => Assert.Equal("Alice", row.Author));

            await driver.WaitForAsync(
                () => tab.IsSearchActive && tab.HistorySummary == "Found 1" && tab.HistoryItems?.Count == 1,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; text {tab.SearchText}");
            Assert.False(staleExposed);
        });
    }

    [Fact]
    public async Task ClearFilter_WithReloadHistoryAndPendingFilterScan_ShowsNewFullHistory()
    {
        using var repo = CreateRepo(
            ("Alice", Today.AddDays(-2), "Alice old"),
            ("Bob", Today.AddDays(-1), "Bob old"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            tab.SetRefreshMode(RefreshMode.Paused);
            repo.Run("config", "user.name", "Carol");
            repo.Run("config", "user.email", "carol@example.invalid");
            repo.WriteFile("file.txt", "new");
            repo.Commit("Carol new");

            var scanCount = 0;
            var firstScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reloadScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseScans = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.FilterScanGateForTests = async (_, _) =>
            {
                var scan = Interlocked.Increment(ref scanCount);
                if (scan == 1)
                {
                    firstScan.TrySetResult();
                }
                else if (scan == 2)
                {
                    reloadScan.TrySetResult();
                }

                await releaseScans.Task;
            };
            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => firstScan.Task.IsCompleted);
            Assert.Equal(2, tab.HistoryItems?.Count);

            var reload = tab.LoadHistoryAsync();
            await driver.WaitForAsync(() => reloadScan.Task.IsCompleted, () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}");
            Assert.Equal(2, tab.HistoryItems?.Count);

            tab.ClearHistoryFilter();
            await driver.WaitForAsync(
                () => !tab.HasActiveFilter && tab.HistoryItems?.Count == 3 && tab.HistorySummary == "3 commits",
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; {tab.FilterSummary}");
            Assert.Contains(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => row.Subject == "Carol new");

            releaseScans.TrySetResult();
            await reload;
            await driver.WaitForAsync(
                () => !tab.HasActiveFilter && tab.HistoryItems?.Count == 3 && tab.HistorySummary == "3 commits",
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; {tab.FilterSummary}");
            tab.FilterScanGateForTests = null;
        });
    }

    [Fact]
    public async Task MetadataSearchWithFilterScanPending_PreservesSelectionAndScroll()
    {
        var commits = Enumerable.Range(1, 140)
            .Select(number => (Author: number % 2 == 0 ? "Alice" : "Bob", Date: Today.AddDays(-(140 - number)), Subject: $"Commit {number:000}"))
            .ToArray();
        using var repo = CreateRepo(commits);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 140);
            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 70);
            var history = new HistoryView(driver);
            await history.PageDownAsync(pages: 2);
            var selectedSha = tab.CommitDetails.SelectedCommit?.Sha;
            var beforePlace = history.Place;
            Assert.NotNull(selectedSha);

            var scanReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.FilterScanGateForTests = async (_, _) =>
            {
                if (scanReached.TrySetResult())
                {
                    await releaseScan.Task;
                }
            };
            AuthorItem(tab, "Bob").IsSelected = true;
            await driver.WaitForAsync(() => scanReached.Task.IsCompleted, () => $"{tab.HistorySummary}; {tab.FilterSummary}");
            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            driver.Window.KeyTextInput("msg:Commit");
            await driver.WaitForAsync(
                () => tab.IsSearchActive && tab.HasPendingSearchResultsForTests,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; pending {tab.HasPendingSearchResultsForTests}");

            releaseScan.TrySetResult();
            await driver.WaitForAsync(
                () => tab.IsSearchActive && tab.HasActiveFilter && tab.HistorySummary == "Found 140"
                    && tab.HistoryItems?.Count == 140 && tab.CommitDetails.SelectedCommit?.Sha == selectedSha && history.Place == beforePlace,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; selected {tab.CommitDetails.SelectedCommit?.Sha}; {history.Place}; before {beforePlace}");
            Assert.Equal(beforePlace, history.Place);
            tab.FilterScanGateForTests = null;
        });
    }

    [Fact]
    public async Task JumpToMatchingCommitOnAnotherBranch_KeepsFilter_AndExcludedCommitClearsIt()
    {
        using var repo = new TempRepo();
        repo.Run("config", "user.name", "Bob");
        repo.Run("config", "user.email", "bob@example.invalid");
        repo.WriteFile("file.txt", "root");
        repo.Commit("Bob root");
        repo.Branch("feature");
        repo.Run("config", "user.name", "Alice");
        repo.Run("config", "user.email", "alice@example.invalid");
        repo.WriteFile("file.txt", "main");
        repo.Commit("Alice main");
        repo.Checkout("feature");
        repo.WriteFile("file.txt", "feature");
        repo.Commit("Alice feature");
        repo.Run("config", "user.name", "Bob");
        repo.Run("config", "user.email", "bob@example.invalid");
        repo.WriteFile("file.txt", "feature bob");
        repo.Commit("Bob feature");
        repo.Checkout("main");
        var aliceFeatureSha = repo.Run("rev-parse", "feature~1").StandardOutput.Trim();
        var bobFeatureSha = repo.Run("rev-parse", "feature").StandardOutput.Trim();

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 1);

            await tab.SelectCommitByShaAsync(aliceFeatureSha);
            await driver.WaitForAsync(
                () => tab.HasActiveFilter && tab.FilterSummary == "Filter: Alice" && tab.ShowAllBranches
                    && tab.HistoryItems?.Count == 2 && tab.CommitDetails.SelectedCommit?.Sha == aliceFeatureSha
                    && SelectedListSha(driver) == aliceFeatureSha,
                () => $"{tab.FilterSummary}; scope all {tab.ShowAllBranches}; count {tab.HistoryItems?.Count}; selected {tab.CommitDetails.SelectedCommit?.Sha}; list {SelectedListSha(driver)}");
            Assert.All(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => Assert.Equal("Alice", row.Author));

            await tab.SelectCommitByShaAsync(bobFeatureSha);
            await driver.WaitForAsync(
                () => !tab.HasActiveFilter && tab.HistoryItems?.Count == 4
                    && tab.CommitDetails.SelectedCommit?.Sha == bobFeatureSha && SelectedListSha(driver) == bobFeatureSha,
                () => $"{tab.FilterSummary}; count {tab.HistoryItems?.Count}; selected {tab.CommitDetails.SelectedCommit?.Sha}; list {SelectedListSha(driver)}");
            Assert.Contains(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => row.Sha == bobFeatureSha);
        });
    }

    [Fact]
    public async Task JumpToFilteredOutCommit_ClearsFilter_AndJumpToIncludedCommit_KeepsIt()
    {
        using var repo = CreateRepo(
            ("Bob", Today.AddDays(-2), "Bob old"),
            ("Alice", Today.AddDays(-1), "Alice middle"),
            ("Alice", Today, "Alice head"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var bobSha = repo.Run("rev-parse", "HEAD~2").StandardOutput.Trim();
            var aliceSha = repo.Run("rev-parse", "HEAD~1").StandardOutput.Trim();
            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 2);

            await tab.SelectCommitByShaAsync(bobSha);
            await driver.WaitForAsync(
                () => !tab.HasActiveFilter && tab.HistoryItems?.Count == 3
                    && tab.CommitDetails.SelectedCommit?.Sha == bobSha && SelectedListSha(driver) == bobSha,
                () => $"{tab.FilterSummary}; selected {tab.CommitDetails.SelectedCommit?.Sha}; list {SelectedListSha(driver)}");
            Assert.Contains(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => row.Sha == bobSha);

            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 2);
            await tab.SelectCommitByShaAsync(aliceSha);
            await driver.WaitForAsync(
                () => tab.HasActiveFilter && tab.HistoryItems?.Count == 2
                    && tab.CommitDetails.SelectedCommit?.Sha == aliceSha && SelectedListSha(driver) == aliceSha,
                () => $"{tab.FilterSummary}; selected {tab.CommitDetails.SelectedCommit?.Sha}; list {SelectedListSha(driver)}");
            var selected = driver.Find<ListBox>("HistoryList").SelectedItems!.OfType<HistoryRow>().Single();
            Assert.Equal(aliceSha, selected.Sha);
            Assert.Null(selected.Graph);
            Assert.Equal("Filter: Alice", tab.FilterSummary);
        });
    }

    [Fact]
    public async Task FileSearchWithFilter_PreservesSelectionAndScroll_AcrossSearchAndReload()
    {
        var commits = Enumerable.Range(1, 140)
            .Select(number => (Author: number % 2 == 0 ? "Alice" : "Bob", Date: Today.AddDays(-(140 - number)), Subject: $"Commit {number:000}"))
            .ToArray();
        using var repo = CreateRepo(commits);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 140);
            AuthorItem(tab, "Alice").IsSelected = true;
            await driver.WaitForAsync(() => tab.HasActiveFilter && tab.HistoryItems?.Count == 70);
            var history = new HistoryView(driver);
            await history.PageDownAsync(pages: 2);
            var selectedSha = tab.CommitDetails.SelectedCommit?.Sha;
            var beforePlace = history.Place;
            Assert.NotNull(selectedSha);

            await PathIndexReadyAsync(driver, tab);
            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            driver.Window.KeyTextInput("file:file.txt");
            await driver.WaitForAsync(
                () => tab.IsSearchActive && tab.HasActiveFilter && tab.HistorySummary == "Found 70" && tab.HistoryItems?.Count == 70
                    && tab.CommitDetails.SelectedCommit?.Sha == selectedSha && history.Place == beforePlace,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; selected {tab.CommitDetails.SelectedCommit?.Sha}; {history.Place}; before {beforePlace}");
            Assert.Equal(selectedSha, tab.CommitDetails.SelectedCommit?.Sha);
            Assert.Equal(beforePlace, history.Place);
            var oldSource = Assert.IsType<SearchResultsSource>(tab.HistoryItems);
            var oldIndex = oldSource.Index;

            await tab.LoadHistoryAsync();
            await driver.WaitForAsync(
                () => tab.IsSearchActive && tab.HasActiveFilter && tab.HistorySummary == "Found 70"
                    && tab.HistoryItems is SearchResultsSource current
                    && !ReferenceEquals(current, oldSource) && !ReferenceEquals(current.Index, oldIndex)
                    && current.Count == 70 && tab.CommitDetails.SelectedCommit?.Sha == selectedSha && history.Place == beforePlace,
                () => $"{tab.HistorySummary}; count {tab.HistoryItems?.Count}; selected {tab.CommitDetails.SelectedCommit?.Sha}; {history.Place}; before {beforePlace}; source {tab.HistoryItems}");
            Assert.Equal(beforePlace, history.Place);
            Assert.All(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => Assert.Equal("Alice", row.Author));
        });
    }

    [Fact]
    public async Task FilterDuringLargeHistoryLoad_GrowsWithEachBatch_BeforeLoadCompletes()
    {
        var commits = Enumerable.Range(1, 620)
            .Select(number => ("Alice", Today.AddDays(number % 2 == 0 ? 0 : -20), $"Commit {number:000}"))
            .ToArray();
        using var repo = CreateRepo(commits);
        await app.RunAsync(async driver =>
        {
            await driver.ViewModel.OpenRepositoryAsync(repo.RepoPath);
            var tab = driver.Tab;
            var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.Session.Runner.StartGate = startGate.Task;
            var firstBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirstBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.HistoryBatchGateForTests = async (batch, token) =>
            {
                if (batch == 1)
                {
                    firstBatch.TrySetResult();
                    await releaseFirstBatch.Task.WaitAsync(token);
                }
            };
            tab.FilterDatePresetIndex = 1; // Last 7 days, while the history batches are still loading.
            startGate.TrySetResult();

            await driver.WaitForAsync(() => firstBatch.Task.IsCompleted, () => $"{tab.HistorySummary}; load {tab.FirstLoad.Status}");
            Assert.False(tab.FirstLoad.IsCompleted);
            await driver.WaitForAsync(
                () => tab.HasActiveFilter && tab.HistoryItems?.Count == 250 && tab.HistorySummary == "250 commits",
                () => $"{tab.HistorySummary}; {tab.FilterSummary}; count {tab.HistoryItems?.Count}; load {tab.FirstLoad.Status}");
            Assert.All(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => Assert.Null(row.Graph));

            releaseFirstBatch.TrySetResult();
            await driver.WaitForAsync(
                () => tab.FirstLoad.IsCompleted && tab.HasActiveFilter && tab.HistoryItems?.Count == 310 && tab.HistorySummary == "310 commits",
                () => $"{tab.HistorySummary}; {tab.FilterSummary}; count {tab.HistoryItems?.Count}; load {tab.FirstLoad.Status}");
            Assert.All(((IList)tab.HistoryItems!).Cast<HistoryRow>(), row => Assert.Null(row.Graph));
            tab.HistoryBatchGateForTests = null;
            tab.Session.Runner.StartGate = Task.CompletedTask;
        });
    }

    [Fact]
    public async Task FilterPanel_AtMinimumWindow_WithLongAuthorName_TrimsTextAndFits()
    {
        var longAuthor = "Alexandria Catherine Montgomery-Fitzgerald the Third of Example House";
        using var repo = CreateRepo(
            (longAuthor, Today.AddDays(-1), "Long author commit"),
            ("Bob", Today, "Bob commit"));
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            var window = driver.Window;
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await driver.WaitForAsync(
                () => window.ClientSize.Width == window.MinWidth && window.ClientSize.Height == window.MinHeight,
                () => $"{window.ClientSize}");
            var (_, flyout, panel) = await OpenFilterPanelAsync(driver);
            await driver.WaitForAsync(() => panel.GetVisualDescendants().OfType<CheckBox>().Any());
            var checkBox = panel.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => ((HistoryFilterAuthor)box.DataContext!).Name == longAuthor);
            var label = checkBox.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == longAuthor);
            Assert.Equal(TextTrimming.CharacterEllipsis, label.TextTrimming);
            Assert.Equal(longAuthor, ToolTip.GetTip(label));
            Assert.NotNull(ToolTip.GetTip(panel.GetVisualDescendants().OfType<Border>().First(border => border.DataContext is HistoryFilterAuthor)));
            var image = panel.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, "Clear filter"));
            Assert.True(image.IsEffectivelyVisible);
            Assert.True(panel.Bounds.Width <= 340.5, $"panel width {panel.Bounds.Width}");
            Assert.True(panel.Bounds.Height < window.Bounds.Height, $"panel height {panel.Bounds.Height}, window height {window.Bounds.Height}");
            Assert.True(label.Bounds.Width <= checkBox.Bounds.Width + 0.5, $"label {label.Bounds.Width} is wider than check box {checkBox.Bounds.Width}");
            var combo = panel.FindControl<ComboBox>("DatePresetBox")!;
            var presetPoint = combo.TranslatePoint(default, panel);
            Assert.NotNull(presetPoint);
            Assert.True(presetPoint.Value.X + combo.Bounds.Width <= panel.Bounds.Width + 0.5, "date preset is clipped on the right");
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);
        });
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static HistoryFilterAuthor AuthorItem(RepoTabViewModel tab, string name) =>
        tab.FilterAuthorItems.Single(item => item.Name == name);

    private static string? SelectedListSha(WindowDriver driver)
    {
        var selected = driver.Find<ListBox>("HistoryList").SelectedItems?.OfType<HistoryRow>().ToList();
        return selected is { Count: 1 } ? selected[0].Sha : null;
    }

    private static async Task<(Button Button, Flyout Flyout, HistoryFilterPanel Panel)> OpenFilterPanelAsync(WindowDriver driver)
    {
        var button = driver.Find<Button>("HistoryFilterButton");
        WindowDriver.Click(button);
        var flyout = Assert.IsType<Flyout>(button.Flyout);
        await driver.WaitForAsync(() => flyout.IsOpen && flyout.Content is HistoryFilterPanel);
        var panel = Assert.IsType<HistoryFilterPanel>(flyout.Content);
        await driver.WaitForAsync(() => panel.IsEffectivelyVisible);
        return (button, flyout, panel);
    }

    // A file search that reads a list that is still built gives partial results first.
    private static Task PathIndexReadyAsync(WindowDriver driver, RepoTabViewModel tab) =>
        driver.WaitForAsync(() => tab.IsPathIndexCompleteForTests, () => "the file list is not ready");

    private static TempRepo CreateRepo(params (string Author, DateOnly Date, string Subject)[] commits)
    {
        var key = "history-filter:" + string.Join('\n', commits.Select(commit => $"{commit.Author}\t{commit.Date.DayNumber}\t{commit.Subject}"));
        return RepoStart.Create(key, repo =>
        {
            var stream = new StringBuilder();
            for (var i = 0; i < commits.Length; i++)
            {
                var (author, date, subject) = commits[i];
                var local = new DateTime(date.Year, date.Month, date.Day, 12, 0, 0, DateTimeKind.Local);
                var seconds = new DateTimeOffset(local).ToUnixTimeSeconds();
                var bytes = Encoding.UTF8.GetByteCount(subject);
                stream.Append("commit refs/heads/main\n")
                    .Append(CultureInfo.InvariantCulture, $"author {author} <author{i}@example.invalid> {seconds} +0000\n")
                    .Append(CultureInfo.InvariantCulture, $"committer {author} <author{i}@example.invalid> {seconds} +0000\n")
                    .Append(CultureInfo.InvariantCulture, $"data {bytes}\n{subject}\n")
                    .Append(CultureInfo.InvariantCulture, $"M 100644 inline file.txt\ndata {bytes}\n{subject}\n");
            }

            repo.Runner.RunAsync(repo.RepoPath, ["fast-import", "--quiet"], new GitOptions { StandardInput = stream.ToString() })
                .GetAwaiter().GetResult();
            repo.Run("reset", "--quiet", "--hard");
        });
    }
}
