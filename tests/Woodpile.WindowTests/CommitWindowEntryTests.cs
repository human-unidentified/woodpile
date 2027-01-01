using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;
using static Woodpile.WindowTests.CommitWindowTests;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CommitWindowEntryTests(HeadlessApp app)
{
    private const string MenuHeader = "Open in new window";

    [Theory]
    [InlineData(PhysicalKey.Digit1, LayoutMode.Bottom)]
    [InlineData(PhysicalKey.Digit2, LayoutMode.Right)]
    [InlineData(PhysicalKey.Digit3, LayoutMode.Off)]
    public async Task DoubleClick_OpensTheCommitWindow(PhysicalKey key, LayoutMode layout)
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            await SwitchLayoutAsync(driver, key, layout);

            WindowDriver.Click(await RowAsync(driver, 1), times: 2);

            await WaitForWindowAsync(driver, Row(tab, 1));
        });
    }

    [Theory]
    [InlineData(RawInputModifiers.Control)]
    [InlineData(RawInputModifiers.Shift)]
    public async Task DoubleClickWithModifier_DoesNotOpen(RawInputModifiers modifier)
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            var row = await RowAsync(driver, 1);
            var point = WindowDriver.CenterOf(row);
            var modifiers = modifier == RawInputModifiers.Control ? WindowDriver.PlatformModifier : modifier;

            driver.Window.MouseMove(point);
            for (var click = 0; click < 2; click++)
            {
                driver.Window.MouseDown(point, MouseButton.Left, modifiers);
                driver.Window.MouseUp(point, MouseButton.Left, modifiers);
            }

            await driver.WaitForIdleAsync();
            Assert.Empty(CommitWindowTests.Windows());
        });
    }

    [Fact]
    public async Task DoubleClickBelowTheRows_DoesNotOpen()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            await RowAsync(driver, 1);
            var list = driver.Find<ListBox>("HistoryList");

            WindowDriver.ClickAt(
                list,
                () => list.TranslatePoint(new(list.Bounds.Width / 2, list.Bounds.Height - 4), driver.Window)!.Value,
                times: 2);

            await driver.WaitForIdleAsync();
            Assert.Empty(CommitWindowTests.Windows());
        });
    }

    [Fact]
    public async Task Enter_OpensTheFocusedCommit()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            WindowDriver.Click(await RowAsync(driver, 1));

            driver.Press(PhysicalKey.Enter);

            await WaitForWindowAsync(driver, Row(tab, 1));
        });
    }

    [Fact]
    public async Task Enter_WithTwoSelectedCommits_DoesNotOpen()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            WindowDriver.Click(await RowAsync(driver, 0));
            var list = driver.Find<ListBox>("HistoryList");
            list.Selection.Select(1);
            await driver.WaitForAsync(() => list.Selection.Count == 2);

            driver.Press(PhysicalKey.Enter);

            await driver.WaitForIdleAsync();
            Assert.Empty(CommitWindowTests.Windows());
        });
    }

    [Fact]
    public async Task EnterInSearch_DoesNotOpen()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            var search = driver.Find<TextBox>("SearchBox");
            search.Focus();
            await driver.WaitForAsync(() => search.IsFocused);

            driver.Press(PhysicalKey.Enter);

            await driver.WaitForIdleAsync();
            Assert.Empty(CommitWindowTests.Windows());
        });
    }

    [Fact]
    public async Task Menu_OpenInNewWindow_IsFirstAndBold()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            (await RowAsync(driver, 1)).RaiseEvent(new ContextRequestedEventArgs());
            MenuItem? item = null;
            await driver.WaitForAsync(() =>
                (item = driver.Window.GetVisualDescendants().OfType<MenuItem>()
                    .LastOrDefault(entry => Equals(entry.Header, MenuHeader) && entry.Bounds.Width > 0)) is not null);

            Assert.NotNull(item);
            var items = item.FindAncestorOfType<ItemsPresenter>()!.GetVisualDescendants().OfType<MenuItem>().ToList();
            Assert.Same(item, items[0]);
            Assert.Equal(FontWeight.SemiBold, item.FontWeight);
            Assert.Single(items, entry => entry.Classes.Contains("defaultAction"));

            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await WaitForWindowAsync(driver, Row(tab, 1));
        });
    }

    [Fact]
    public async Task OffLayout_NeverShowsTheDetailsPane()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            await SwitchLayoutAsync(driver, PhysicalKey.Digit3, LayoutMode.Off);
            var details = driver.Find<Border>("DetailsBorder");
            Assert.False(details.IsVisible);

            WindowDriver.Click(await RowAsync(driver, 1), times: 2);
            await WaitForWindowAsync(driver, Row(tab, 1));
            Assert.False(details.IsVisible);

            driver.Window.Activate();
            WindowDriver.Click(await RowAsync(driver, 0));
            driver.Press(PhysicalKey.Enter);
            await WaitForWindowAsync(driver, Row(tab, 0));
            Assert.False(details.IsVisible);
        });
    }

    private static async Task SwitchLayoutAsync(WindowDriver driver, PhysicalKey key, LayoutMode layout)
    {
        driver.Press(key, WindowDriver.PlatformModifier);
        await driver.WaitForAsync(() => driver.ViewModel.Layout == layout);
        driver.Window.UpdateLayout();
    }

    private static async Task<ListBoxItem> RowAsync(WindowDriver driver, int index)
    {
        var list = driver.Find<ListBox>("HistoryList");
        await driver.WaitForAsync(() => list.ContainerFromIndex(index) is { Bounds.Height: > 0 });
        return (ListBoxItem)list.ContainerFromIndex(index)!;
    }

    private static Task WaitForWindowAsync(WindowDriver driver, HistoryRow commit) =>
        driver.WaitForAsync(() => CommitWindowTests.Windows().Any(window =>
            window.DataContext is CommitWindowViewModel model && model.Commit.Sha == commit.Sha));

    private static TempRepo CreateRepo() =>
        RepoStart.Create("commit-window-entry", repo =>
        {
            repo.WriteFile("a.txt", "one\n");
            repo.Commit("First");
            repo.WriteFile("a.txt", "two\n");
            repo.Commit("Second");
        });
}
