using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class HistoryWindowTests(HeadlessApp app)
{
    private const int CommitCount = 300;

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
}
