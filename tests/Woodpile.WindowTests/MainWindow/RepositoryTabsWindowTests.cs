using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Avalonia.Headless;
using Woodpile.Git.Blame;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RepositoryTabsWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task ClickOnATab_ActivatesIt()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var firstTab = await driver.OpenAsync(first, commits: 1);
            var secondTab = await driver.OpenAsync(second, commits: 1);
            var row = await WaitForRowAsync(driver, firstTab);

            WindowDriver.Click(row.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == firstTab.Title));

            await driver.WaitForAsync(() => ReferenceEquals(driver.ViewModel.ActiveTab, firstTab));
            Assert.NotSame(firstTab, secondTab);
        });
    }

    [Fact]
    public async Task CloseButton_ClosesItsTab()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var firstTab = await driver.OpenAsync(first, commits: 1);
            var secondTab = await driver.OpenAsync(second, commits: 1);
            var row = await WaitForRowAsync(driver, firstTab);
            await driver.WaitForIdleAsync();

            WindowDriver.Click(row.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "Close tab"));

            await driver.ConfirmCloseAsync(driver.Window);
            await driver.WaitForAsync(() => driver.ViewModel.Tabs.Count == 1);
            Assert.Same(secondTab, driver.ViewModel.Tabs.Single());
        });
    }

    [Fact]
    public async Task ContextMenu_HasRenameAndCloseOthers()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var row = await WaitForRowAsync(driver, tab);

            row.RaiseEvent(new ContextRequestedEventArgs());

            MenuItem[] items = [];
            await driver.WaitForAsync(() => (items = driver.Window.GetVisualDescendants().OfType<MenuItem>()
                .Where(item => item.Header is "Rename repository…" or "Close other tabs").ToArray()).Length == 2);
            Assert.False(items.Single(item => Equals(item.Header, "Close other tabs")).IsEnabled);
        });
    }

    [Fact]
    public async Task MoveRight_OfTheActiveTab_KeepsItActive()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var firstTab = await driver.OpenAsync(first, commits: 1);
            var secondTab = await driver.OpenAsync(second, commits: 1);
            driver.ViewModel.ActiveTab = firstTab;
            var row = await WaitForRowAsync(driver, firstTab);
            var changes = 0;
            driver.ViewModel.PropertyChanged += (_, e) =>
                changes += e.PropertyName == nameof(MainWindowViewModel.ActiveTab) ? 1 : 0;

            var items = await OpenTabMenuAsync(driver, row);
            WindowDriver.Click(items.Single(item => Equals(item.Header, "Move right")));

            await driver.WaitForAsync(() => ReferenceEquals(driver.ViewModel.Tabs[1], firstTab));
            var movedRow = await WaitForRowAsync(driver, firstTab);
            var otherRow = await WaitForRowAsync(driver, secondTab);
            await driver.WaitForAsync(() => movedRow.Bounds.X > otherRow.Bounds.X);
            Assert.Same(firstTab, driver.ViewModel.ActiveTab);
            Assert.Equal(0, changes);
        });
    }

    [Fact]
    public async Task ContextMenu_FirstAndLastTab_DisableTheirMove()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var firstTab = await driver.OpenAsync(first, commits: 1);
            var secondTab = await driver.OpenAsync(second, commits: 1);

            var items = await OpenTabMenuAsync(driver, await WaitForRowAsync(driver, firstTab));
            Assert.False(items.Single(item => Equals(item.Header, "Move left")).IsEnabled);
            Assert.True(items.Single(item => Equals(item.Header, "Move right")).IsEnabled);
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !driver.Window.GetVisualDescendants().OfType<MenuItem>().Any(item => Equals(item.Header, "Move left")));

            items = await OpenTabMenuAsync(driver, await WaitForRowAsync(driver, secondTab));
            Assert.True(items.Single(item => Equals(item.Header, "Move left")).IsEnabled);
            Assert.False(items.Single(item => Equals(item.Header, "Move right")).IsEnabled);
        });
    }

    [Fact]
    public async Task ShiftF10_OnAFocusedTab_OpensItsMenu()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var row = await WaitForRowAsync(driver, tab);
            Assert.True(row.Focus(NavigationMethod.Tab));

            driver.Press(PhysicalKey.F10, RawInputModifiers.Shift);

            await driver.WaitForAsync(() => driver.Window.GetVisualDescendants().OfType<MenuItem>().Any(item => Equals(item.Header, "Move left")));
        });
    }

    [Fact]
    public async Task ManyTabs_ScrollButtonsAppearAndDisappear_AndTheActiveTabShows()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(1);
        using var third = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tabs = await OpenNarrowAsync(driver, first, second, third);
            var left = await WaitForScrollButtonAsync(driver, "Scroll tabs left");
            var right = await WaitForScrollButtonAsync(driver, "Scroll tabs right");

            await driver.WaitForAsync(() => IsInView(driver, tabs[2]) && left.IsEnabled && !right.IsEnabled);

            driver.ViewModel.ActiveTab = tabs[0];
            await driver.WaitForAsync(() => IsInView(driver, tabs[0]) && !left.IsEnabled && right.IsEnabled);
            WindowDriver.Click(right);
            await driver.WaitForAsync(() => left.IsEnabled);

            driver.ViewModel.CloseTab(tabs[1]);
            driver.ViewModel.CloseTab(tabs[2]);
            await driver.WaitForAsync(() => !left.IsVisible && !right.IsVisible);
        });
    }

    [Fact]
    public async Task Wheel_ScrollsTheTabs()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(1);
        using var third = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tabs = await OpenNarrowAsync(driver, first, second, third);
            var left = await WaitForScrollButtonAsync(driver, "Scroll tabs left");
            await driver.WaitForAsync(() => IsInView(driver, tabs[2]) && left.IsEnabled);
            var list = driver.Find<RepositoryTabsView>("RepositoryTabsHost").FindControl<ListBox>("TabsList")!;

            for (var step = 0; step < 30; step++)
            {
                driver.Window.MouseWheel(WindowDriver.CenterOf(list), new Vector(0, 1));
            }

            await driver.WaitForAsync(() => IsInView(driver, tabs[0]) && !left.IsEnabled);
        });
    }

    [Fact]
    public async Task MoveRight_BehindTheEdge_ShowsTheTab()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(1);
        using var third = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tabs = await OpenNarrowAsync(driver, first, second, third);
            driver.ViewModel.ActiveTab = tabs[0];
            await driver.WaitForAsync(() => IsInView(driver, tabs[0]));

            var items = await OpenTabMenuAsync(driver, await WaitForRowAsync(driver, tabs[0]));
            WindowDriver.Click(items.Single(item => Equals(item.Header, "Move right")));

            await driver.WaitForAsync(() => ReferenceEquals(driver.ViewModel.Tabs[1], tabs[0]) && IsInView(driver, tabs[0]));
        });
    }

    [Fact]
    public Task Drag_OfAnInactiveTab_ActivatesAndMovesIt() => WithTwoTabsAsync(async (driver, tabs, rows) =>
    {
        WindowDriver.Drag(Title(rows[0]), () => RightOf(rows[1]));

        await driver.WaitForAsync(() => ReferenceEquals(driver.ViewModel.Tabs[1], tabs[0]));
        Assert.Same(tabs[0], driver.ViewModel.ActiveTab);
    });

    [Fact]
    public Task Drag_OfTheActiveTab_MovesItAndKeepsItActive() => WithTwoTabsAsync(async (driver, tabs, rows) =>
    {
        var changes = 0;
        driver.ViewModel.PropertyChanged += (_, e) =>
            changes += e.PropertyName == nameof(MainWindowViewModel.ActiveTab) ? 1 : 0;

        WindowDriver.Drag(Title(rows[1]), () => LeftOf(rows[0]));

        await driver.WaitForAsync(() => ReferenceEquals(driver.ViewModel.Tabs[0], tabs[1]));
        Assert.Same(tabs[1], driver.ViewModel.ActiveTab);
        Assert.Equal(0, changes);
    });

    [Fact]
    public Task SmallMove_IsAClick() => WithTwoTabsAsync((driver, tabs, rows) =>
    {
        var start = WindowDriver.CenterOf(Title(rows[0]));

        WindowDriver.Drag(Title(rows[0]), () => start.WithX(start.X + 5));

        Assert.Equal(tabs, driver.ViewModel.Tabs);
        Assert.Same(tabs[0], driver.ViewModel.ActiveTab);
        Assert.DoesNotContain("dragging", rows[0].Classes);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Escape_CancelsTheDragAndKeepsBlameOpen() => WithTwoTabsAsync(async (driver, tabs, rows) =>
    {
        await tabs[1].OpenBlameAsync(new BlameTarget("file.txt"));
        await driver.WaitForAsync(() => tabs[1].IsBlameView);
        WindowDriver.Press(Title(rows[1]), MouseButton.Left);
        driver.Window.MouseMove(LeftOf(rows[0]), RawInputModifiers.LeftMouseButton);
        Assert.Contains("dragging", rows[1].Classes);

        driver.Press(PhysicalKey.Escape);
        driver.Window.MouseUp(LeftOf(rows[0]), MouseButton.Left);

        Assert.DoesNotContain("dragging", rows[1].Classes);
        Assert.Equal(tabs, driver.ViewModel.Tabs);
        Assert.True(tabs[1].IsBlameView);
    });

    [Fact]
    public Task CaptureLost_CancelsTheDrag() => WithTwoTabsAsync((driver, tabs, rows) =>
    {
        IPointer? pointer = null;
        driver.Window.AddHandler(InputElement.PointerMovedEvent, (_, e) => pointer = e.Pointer, handledEventsToo: true);
        WindowDriver.Press(Title(rows[0]), MouseButton.Left);
        driver.Window.MouseMove(RightOf(rows[1]), RawInputModifiers.LeftMouseButton);
        Assert.Contains("dragging", rows[0].Classes);

        pointer!.Capture(null);
        driver.Window.MouseUp(RightOf(rows[1]), MouseButton.Left);

        Assert.DoesNotContain("dragging", rows[0].Classes);
        Assert.Equal(tabs, driver.ViewModel.Tabs);
        return Task.CompletedTask;
    });

    [Fact]
    public Task PressOnTheCloseButton_DoesNotDrag() => WithTwoTabsAsync((driver, tabs, rows) =>
    {
        var close = rows[0].GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == "Close tab");

        WindowDriver.Drag(close, () => RightOf(rows[1]));

        Assert.Equal(tabs, driver.ViewModel.Tabs);
        return Task.CompletedTask;
    });

    [Fact]
    public Task MiddleButton_DoesNotDrag() => WithTwoTabsAsync((driver, tabs, rows) =>
    {
        WindowDriver.Press(Title(rows[0]), MouseButton.Middle);
        driver.Window.MouseMove(RightOf(rows[1]), RawInputModifiers.MiddleMouseButton);
        driver.Window.MouseUp(RightOf(rows[1]), MouseButton.Middle);

        Assert.Equal(tabs, driver.ViewModel.Tabs);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task DragToTheEdge_ScrollsTheTabs()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(1);
        using var third = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tabs = await OpenNarrowAsync(driver, first, second, third);
            var left = await WaitForScrollButtonAsync(driver, "Scroll tabs left");
            await driver.WaitForAsync(() => IsInView(driver, tabs[2]) && left.IsEnabled);
            var list = driver.Find<RepositoryTabsView>("RepositoryTabsHost").FindControl<ListBox>("TabsList")!;
            var edge = list.TranslatePoint(new Point(2, list.Bounds.Height / 2), driver.Window)!.Value;

            WindowDriver.Press(Title(await WaitForRowAsync(driver, tabs[2])), MouseButton.Left);
            driver.Window.MouseMove(edge, RawInputModifiers.LeftMouseButton);
            await driver.WaitForAsync(() => !left.IsEnabled);
            var line = driver.Find<RepositoryTabsView>("RepositoryTabsHost").FindControl<Border>("DropLine")!;
            await driver.WaitForAsync(() => line.IsVisible && Canvas.GetLeft(line) >= 0);
            driver.Window.MouseUp(edge, MouseButton.Left);

            await driver.WaitForAsync(() => ReferenceEquals(driver.ViewModel.Tabs[0], tabs[2]));
        });
    }

    private async Task WithTwoTabsAsync(Func<WindowDriver, RepoTabViewModel[], ListBoxItem[], Task> test)
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var firstTab = await driver.OpenAsync(first, commits: 1);
            var secondTab = await driver.OpenAsync(second, commits: 1);
            ListBoxItem[] rows = [await WaitForRowAsync(driver, firstTab), await WaitForRowAsync(driver, secondTab)];
            await driver.WaitForIdleAsync();
            await test(driver, [firstTab, secondTab], rows);
        });
    }

    private static TextBlock Title(ListBoxItem row) =>
        row.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == ((RepoTabViewModel)row.DataContext!).Title);

    private static Point LeftOf(ListBoxItem row) =>
        row.TranslatePoint(new Point(4, row.Bounds.Height / 2), WindowDriver.WindowOf(row))!.Value;

    private static Point RightOf(ListBoxItem row) =>
        row.TranslatePoint(new Point(row.Bounds.Width - 4, row.Bounds.Height / 2), WindowDriver.WindowOf(row))!.Value;

    private static async Task<RepoTabViewModel[]> OpenNarrowAsync(WindowDriver driver, params TempRepo[] repos)
    {
        driver.Window.Width = driver.Window.MinWidth;
        var tabs = new List<RepoTabViewModel>();
        foreach (var repo in repos)
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.ViewModel.SetRepositoryDisplayName(tab.RepoPath, $"A repository with a very long name, number {tabs.Count}");
            tabs.Add(tab);
        }

        // The names grew after each tab got its place, so select the last one again.
        driver.ViewModel.ActiveTab = tabs[0];
        driver.ViewModel.ActiveTab = tabs[^1];
        return [.. tabs];
    }

    private static bool IsInView(WindowDriver driver, RepoTabViewModel tab)
    {
        var list = driver.Find<RepositoryTabsView>("RepositoryTabsHost").FindControl<ListBox>("TabsList")!;
        var row = list.ContainerFromItem(tab);
        return row?.TranslatePoint(default, list) is { } origin
            && origin.X >= -1 && origin.X + row.Bounds.Width <= list.Bounds.Width + 1;
    }

    private static async Task<RepeatButton> WaitForScrollButtonAsync(WindowDriver driver, string name)
    {
        RepeatButton? found = null;
        await driver.WaitForAsync(() => (found = driver.Window.GetVisualDescendants().OfType<RepeatButton>()
            .FirstOrDefault(button => AutomationProperties.GetName(button) == name)) is { IsEffectivelyVisible: true, Bounds.Width: > 0 });
        return found!;
    }

    private static async Task<MenuItem[]> OpenTabMenuAsync(WindowDriver driver, ListBoxItem row)
    {
        row.RaiseEvent(new ContextRequestedEventArgs());
        MenuItem[] items = [];
        await driver.WaitForAsync(() => (items = driver.Window.GetVisualDescendants().OfType<MenuItem>()
            .Where(item => item.Header is "Move left" or "Move right" && item.Bounds.Width > 0).ToArray()).Length == 2);
        return items;
    }

    private static async Task<ListBoxItem> WaitForRowAsync(WindowDriver driver, RepoTabViewModel tab)
    {
        ListBoxItem? row = null;
        await driver.WaitForAsync(() => (row = driver.Window.GetVisualDescendants().OfType<ListBoxItem>()
            .FirstOrDefault(item => ReferenceEquals(item.DataContext, tab))) is { Bounds.Width: > 0 });
        return row!;
    }
}
