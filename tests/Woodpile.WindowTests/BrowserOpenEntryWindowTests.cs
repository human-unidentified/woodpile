using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class BrowserOpenEntryWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task HistoryCommitMenu_OpensFixedSnapshot_AndReusesThatWindow()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("a.txt", "two\n");
        repo.Commit("Second");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            await SelectCommitAsync(driver, "First");
            driver.Find<ListBox>("HistoryList").RaiseEvent(new ContextRequestedEventArgs());
            var menuItem = await FindMenuItemAsync(driver, driver.Window, "Browse files at this commit");
            menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await driver.WaitForAsync(() => Browsers().Count == 1);
            var browser = Browsers().Single();
            var model = Assert.IsType<RepoBrowserViewModel>(browser.DataContext);
            await driver.WaitForAsync(() => model.CommitSha == first && !model.IsContentsLoading);
            Assert.Equal(first, model.Reference);
            Assert.True(model.IsContentsMode);
            Assert.True(model.IsRootSelected);
            await driver.WaitForAsync(() => browser.IsActive);

            driver.Window.Activate();
            await driver.WaitForAsync(() => driver.Window.IsActive);
            driver.Find<ListBox>("HistoryList").RaiseEvent(new ContextRequestedEventArgs());
            menuItem = await FindMenuItemAsync(driver, driver.Window, "Browse files at this commit");
            menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await driver.WaitForAsync(() => browser.IsActive);
            Assert.Single(Browsers());
            Assert.Equal(first, model.Reference);
        });
    }

    [Fact]
    public async Task CommitFileMenu_OpensHistoryAtCommitSnapshot_AndExistingWindowSelectsNewNode()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("b.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("a.txt", "two\n");
        repo.Commit("Second");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            await SelectCommitAsync(driver, "First");
            await SelectCommitFileAsync(driver, tab, "a.txt");
            driver.Find<ListBox>("CommitFilesList").RaiseEvent(new ContextRequestedEventArgs());
            var menuItem = await FindMenuItemAsync(driver, driver.Window, "File history at this commit in Browse files");
            menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await driver.WaitForAsync(() => Browsers().Count == 1);
            var browser = Browsers().Single();
            var model = Assert.IsType<RepoBrowserViewModel>(browser.DataContext);
            await driver.WaitForAsync(() =>
                model.CommitSha == first
                && model.SelectedRow?.Path == "a.txt"
                && model.DetailMode == BrowserDetailMode.History
                && model.History is { IsLoading: false, Entries.Count: > 0 });
            Assert.True(model.IsHistoryMode);
            Assert.True(model.Reference == first);

            driver.Window.Activate();
            await driver.WaitForAsync(() => driver.Window.IsActive);
            await SelectCommitFileAsync(driver, tab, "b.txt");
            driver.Find<ListBox>("CommitFilesList").RaiseEvent(new ContextRequestedEventArgs());
            menuItem = await FindMenuItemAsync(driver, driver.Window, "File history at this commit in Browse files");
            menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await driver.WaitForAsync(() => browser.IsActive && model.SelectedRow?.Path == "b.txt");
            Assert.Single(Browsers());
            Assert.Equal(first, model.Reference);
            Assert.Equal(BrowserDetailMode.History, model.DetailMode);
            Assert.Equal("History: b.txt (file)", model.History?.Header);
        });
    }

    [Fact]
    public async Task CommitFileMenu_OnASubmodule_OpensItsHistoryAsASubmodule()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        Directory.CreateDirectory(Path.Combine(repo.RepoPath, "sub"));
        repo.Run("update-index", "--add", "--cacheinfo", "160000", first, "sub");
        repo.Run("commit", "--quiet", "-m", "Add sub");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            await SelectCommitAsync(driver, "Add sub");
            await ClickCommitFileMenuItemAsync(driver, tab, "sub");

            await driver.WaitForAsync(() => Browsers().Count == 1);
            var model = Assert.IsType<RepoBrowserViewModel>(Browsers().Single().DataContext);
            await driver.WaitForAsync(() => model.History is { IsLoading: false, Entries.Count: > 0, DiffHeader.Length: > 0 });
            Assert.Equal("sub", model.SelectedRow?.Path);
            Assert.Equal("History: sub (submodule)", model.History!.Header);
            Assert.StartsWith("Changes in sub (submodule): ", model.History.DiffHeader, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ChangesFileMenu_OpensHistoryAtHeadSnapshot()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        var older = Head(repo);
        repo.WriteFile("a.txt", "two\n");
        repo.Commit("Second");
        var head = Head(repo);
        Assert.NotEqual(older, head);
        repo.WriteFile("a.txt", "working\n");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var list = driver.Find<ListBox>("UnstagedChangesList");
            await driver.WaitForAsync(() =>
                tab.IsChangesView
                && list.GetRealizedContainers().Any(row => row.DataContext is ChangeFileRow { File.Path: "a.txt" }));
            var row = list.GetRealizedContainers().Single(row => row.DataContext is ChangeFileRow { File.Path: "a.txt" });
            WindowDriver.Click(row);
            await driver.WaitForAsync(() => tab.SelectedChangeRows is [ChangeFileRow { File.Path: "a.txt" }]);

            list.RaiseEvent(new ContextRequestedEventArgs());
            var item = await FindMenuItemAsync(driver, driver.Window, "File history at HEAD in Browse files");
            Assert.True(item.IsEnabled);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await driver.WaitForAsync(() => Browsers().Count == 1);
            var browser = Browsers().Single();
            var model = Assert.IsType<RepoBrowserViewModel>(browser.DataContext);
            await driver.WaitForAsync(() =>
                model.CommitSha == head
                && model.SelectedRow?.Path == "a.txt"
                && model.DetailMode == BrowserDetailMode.History
                && model.History is { IsLoading: false, Entries.Count: > 0 });
            Assert.Equal(head, model.Reference);
            Assert.NotEqual(older, model.CommitSha);
        });
    }

    [Fact]
    public async Task ComparisonCommitFileMenu_DisablesFileHistoryWithHint_AndOpensNoWindow()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("a.txt", "two\n");
        repo.Commit("Second");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var rows = tab.HistoryItems!.Cast<HistoryRow>().ToArray();
            await tab.CommitDetails.ShowCommitComparisonAsync(rows[1], rows[0]);
            await driver.WaitForAsync(() => tab.CommitDetails.IsComparingCommits && !tab.CommitDetails.IsCommitFilesStale && tab.CommitDetails.CommitFileRows is not null);
            await SelectCommitFileAsync(driver, tab, "a.txt");

            driver.Find<ListBox>("CommitFilesList").RaiseEvent(new ContextRequestedEventArgs());
            var item = await FindMenuItemAsync(driver, driver.Window, "File history at this commit in Browse files");

            Assert.False(item.IsEnabled);
            Assert.Equal(DisabledActionRules.FileHistoryComparisonHint, ToolTip.GetTip(item));
            Assert.Empty(Browsers());
        });
    }

    [Fact]
    public async Task FileHistoryOverlay_OpenInBrowser_UsesHeadAndExplainsSource()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("a.txt", "two\n");
        repo.Commit("Second");
        var head = Head(repo);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            await tab.FileHistory.OpenAsync("a.txt");
            await driver.WaitForAsync(() =>
                tab.FileHistory is { IsOpen: true, CurrentPath: "a.txt", CanOpenInBrowser: true }
                && tab.FileHistory.BrowserOpenToolTip.Contains("at HEAD", StringComparison.Ordinal));

            var button = driver.Window.GetVisualDescendants().OfType<Button>()
                .Single(entry => entry.IsEffectivelyVisible && Equals(entry.Content, "Open in browser"));
            Assert.True(button.IsEnabled);
            Assert.Equal(tab.FileHistory.BrowserOpenToolTip, ToolTip.GetTip(button));
            WindowDriver.Click(button);

            await driver.WaitForAsync(() => Browsers().Count == 1);
            var browser = Browsers().Single();
            var model = Assert.IsType<RepoBrowserViewModel>(browser.DataContext);
            await driver.WaitForAsync(() =>
                model.CommitSha == head
                && model.SelectedRow?.Path == "a.txt"
                && model.DetailMode == BrowserDetailMode.History
                && model.History is { IsLoading: false, Entries.Count: > 0 });
            Assert.Equal(head, model.Reference);
            Assert.True(tab.IsFileHistoryView);
        });
    }

    [Fact]
    public async Task FileHistoryOverlay_OpenInBrowserButton_FitsAtMinimumWindowSize()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            await tab.FileHistory.OpenAsync("a.txt");
            var window = driver.Window;
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            var overlay = window.FindControl<Grid>("FileHistoryOverlay")!;
            var grid = window.FindControl<Grid>("FileHistoryGrid")!;
            grid.ColumnDefinitions[0].Width = new GridLength(LayoutLimits.FileHistoryListMinWidth);
            window.UpdateLayout();
            var blame = overlay.GetVisualDescendants().OfType<Button>()
                .Single(button => button.IsVisible && Equals(button.Content, "Blame"));
            var header = Assert.IsType<StackPanel>(blame.Parent);
            var buttons = header.Children.OfType<Button>().ToList();
            Assert.Equal(3, buttons.Count);
            foreach (var button in buttons)
            {
                var topLeft = button.TranslatePoint(default, overlay);
                var topRight = button.TranslatePoint(new Point(button.Bounds.Width, 0), overlay);
                Assert.True(topLeft.HasValue && topRight.HasValue);
                Assert.True(topLeft.Value.X >= -0.5, $"{button.Content} starts left of the overlay.");
                Assert.True(
                    topRight.Value.X <= grid.ColumnDefinitions[0].ActualWidth + 0.5,
                    $"{button.Content} ends at {topRight.Value.X:0.0}, past the list column {grid.ColumnDefinitions[0].ActualWidth:0.0}.");
            }

            for (var i = 0; i < buttons.Count; i++)
            {
                for (var j = i + 1; j < buttons.Count; j++)
                {
                    var first = buttons[i].TranslatePoint(default, overlay)!.Value;
                    var second = buttons[j].TranslatePoint(default, overlay)!.Value;
                    var firstRight = first.X + buttons[i].Bounds.Width;
                    var secondRight = second.X + buttons[j].Bounds.Width;
                    Assert.True(
                        firstRight <= second.X + 0.5 || secondRight <= first.X + 0.5,
                        $"{buttons[i].Content} and {buttons[j].Content} overlap.");
                }
            }
        });
    }

    [Fact]
    public async Task BrowserHistoryMenu_OpensSecondWindowAtEntrySha_AndOriginalKeepsItsRef()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("a.txt", "two\n");
        repo.Commit("Second");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            var (browser, model) = await OpenBrowserAsync(driver);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() =>
                model.DetailMode == BrowserDetailMode.History
                && model.History is { IsLoading: false, Entries.Count: 2 } history
                && history.Entries.Any(entry => entry.Sha == first));
            var history = model.History!;
            var entry = history.Entries.Single(item => item.Sha == first);
            var historyView = browser.FindControl<RepoHistoryView>("HistoryView")!;
            var list = historyView.FindControl<ListBox>("HistoryList")!;
            await driver.WaitForAsync(() => list.GetRealizedContainers().OfType<ListBoxItem>()
                .Any(row => row.DataContext is FileHistoryEntry item && item.Sha == first));
            var container = list.GetRealizedContainers().OfType<ListBoxItem>()
                .Single(row => row.DataContext is FileHistoryEntry item && item.Sha == first);
            container.RaiseEvent(new ContextRequestedEventArgs());
            await driver.WaitForAsync(() => history.SelectedEntry?.Sha == first);
            var item = await FindMenuItemAsync(driver, browser, "Browse files at this commit");
            Assert.True(item.IsEnabled);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await driver.WaitForAsync(() => Browsers().Count == 2);
            var second = Browsers().Single(window => !ReferenceEquals(window, browser));
            var secondModel = Assert.IsType<RepoBrowserViewModel>(second.DataContext);
            await driver.WaitForAsync(() =>
                secondModel.CommitSha == first
                && secondModel.SelectedRow?.Path == "a.txt"
                && secondModel.DetailMode == BrowserDetailMode.History
                && secondModel.History is { IsLoading: false, Entries.Count: > 0 });
            Assert.Equal(first, secondModel.Reference);
            Assert.Equal("refs/heads/main", model.Reference);
            Assert.Equal("a.txt", model.SelectedRow?.Path);
            Assert.True(model.IsHistoryMode);

            browser.Activate();
            await driver.WaitForAsync(() => browser.IsActive);
            container.RaiseEvent(new ContextRequestedEventArgs());
            var again = await FindMenuItemAsync(driver, browser, "Browse files at this commit");
            Assert.True(again.IsEnabled);
            again.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await driver.WaitForAsync(() => second.IsActive);
            Assert.Equal(2, Browsers().Count);
            Assert.Equal("refs/heads/main", model.Reference);
        });
    }

    [Fact]
    public async Task DeletedCommitFile_OpensFallbackSelectionDirectlyInHistory()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("Add");
        repo.Run("rm", "--quiet", "a.txt");
        repo.Commit("Remove");
        var removeSha = Head(repo);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            await SelectCommitAsync(driver, "Remove");
            await SelectCommitFileAsync(driver, tab, "a.txt");
            driver.Find<ListBox>("CommitFilesList").RaiseEvent(new ContextRequestedEventArgs());
            var item = await FindMenuItemAsync(driver, driver.Window, "File history at this commit in Browse files");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await driver.WaitForAsync(() => Browsers().Count == 1);
            var browser = Browsers().Single();
            var model = Assert.IsType<RepoBrowserViewModel>(browser.DataContext);
            await driver.WaitForAsync(() =>
                model.CommitSha == removeSha
                && model.HasBanner
                && model.DetailMode == BrowserDetailMode.History
                && model.History is { IsLoading: false });
            Assert.True(model.IsRootSelected);
            Assert.Contains("a.txt does not exist at", model.Banner, StringComparison.Ordinal);
            Assert.Equal("History: repository root", model.History!.Header);
        });
    }

    [Fact]
    public async Task BrowserHistoryMenu_CapturesNodePathWhenTheMenuOpens()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("b.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("a.txt", "two\n");
        repo.WriteFile("b.txt", "two\n");
        repo.Commit("Second");
        var second = Head(repo);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            var (browser, model) = await OpenBrowserAsync(driver);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() =>
                model.DetailMode == BrowserDetailMode.History
                && model.History is { IsLoading: false, Entries.Count: > 0 }
                && model.History.Entries.Any(entry => entry.Sha == second));
            var historyView = browser.FindControl<RepoHistoryView>("HistoryView")!;
            var list = historyView.FindControl<ListBox>("HistoryList")!;
            await driver.WaitForAsync(() => list.GetRealizedContainers().OfType<ListBoxItem>()
                .Any(row => row.DataContext is FileHistoryEntry { Sha: var sha } && sha == second));
            var container = list.GetRealizedContainers().OfType<ListBoxItem>()
                .Single(row => row.DataContext is FileHistoryEntry { Sha: var sha } && sha == second);
            container.RaiseEvent(new ContextRequestedEventArgs());
            var item = await FindMenuItemAsync(driver, browser, "Browse files at this commit");

            await model.SelectPathAsync("b.txt");
            await driver.WaitForAsync(() => model.SelectedRow?.Path == "b.txt");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await driver.WaitForAsync(() => Browsers().Count == 2);
            var secondWindow = Browsers().Single(window => !ReferenceEquals(window, browser));
            var secondModel = Assert.IsType<RepoBrowserViewModel>(secondWindow.DataContext);
            await driver.WaitForAsync(() =>
                secondModel.SelectedRow?.Path == "a.txt"
                && secondModel.DetailMode == BrowserDetailMode.History
                && secondModel.History is { IsLoading: false, Entries.Count: > 0 });
            Assert.Equal(second, secondModel.Reference);
        });
    }

    [Fact]
    public async Task BrowserHistoryMenu_ShiftF10OpensForSelectedEntry()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("a.txt", "two\n");
        repo.Commit("Second");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            var (browser, model) = await OpenBrowserAsync(driver);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() =>
                model.DetailMode == BrowserDetailMode.History
                && model.History is { IsLoading: false, Entries.Count: 2 }
                && model.History.Entries.Any(entry => entry.Sha == first));
            var historyView = browser.FindControl<RepoHistoryView>("HistoryView")!;
            var list = historyView.FindControl<ListBox>("HistoryList")!;
            await driver.WaitForAsync(() => list.GetRealizedContainers().OfType<ListBoxItem>()
                .Any(row => row.DataContext is FileHistoryEntry { Sha: var sha } && sha == first));
            var container = list.GetRealizedContainers().OfType<ListBoxItem>()
                .Single(row => row.DataContext is FileHistoryEntry { Sha: var sha } && sha == first);
            WindowDriver.Click(container);
            await driver.WaitForAsync(() =>
                list.IsKeyboardFocusWithin && model.History is { SelectedEntry.Sha: var selected } && selected == first);

            WindowDriver.Press(browser, PhysicalKey.F10, RawInputModifiers.Shift);
            var item = await FindMenuItemAsync(driver, browser, "Browse files at this commit");
            Assert.True(item.IsEnabled);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await driver.WaitForAsync(() => Browsers().Count == 2);
            var second = Browsers().Single(window => !ReferenceEquals(window, browser));
            var secondModel = Assert.IsType<RepoBrowserViewModel>(second.DataContext);
            await driver.WaitForAsync(() => secondModel.CommitSha == first && secondModel.Reference == first);
        });
    }

    [Fact]
    public async Task OverlayBrowseButton_IsDisabledWithoutATab()
    {
        await app.RunAsync(driver =>
        {
            var button = driver.Window.GetVisualDescendants().OfType<Button>()
                .Single(entry => Equals(entry.Content, "Open in browser"));
            Assert.False(button.IsEnabled);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task CollisionNavigation_FromOlderRefSwitch_DoesNotOverrideNewerSelection()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("b.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.SetRefreshMode(RefreshMode.Paused);
            await ClickCommitFileMenuItemAsync(driver, tab, "a.txt");
            await driver.WaitForAsync(() => Browsers().Count == 1);
            var snapshotWindow = Browsers().Single();
            var snapshotModel = Assert.IsType<RepoBrowserViewModel>(snapshotWindow.DataContext);
            await driver.WaitForAsync(() =>
                snapshotModel.CommitSha == first
                && snapshotModel.SelectedRow?.Path == "a.txt"
                && snapshotModel.DetailMode == BrowserDetailMode.History
                && snapshotModel.History is { IsLoading: false });

            driver.Window.Activate();
            await driver.WaitForAsync(() => driver.Window.IsActive);
            driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            await driver.WaitForAsync(() => Browsers().Count == 2);
            var sourceWindow = Browsers().Single(window => !ReferenceEquals(window, snapshotWindow));
            var sourceModel = Assert.IsType<RepoBrowserViewModel>(sourceWindow.DataContext);
            await driver.WaitForAsync(() =>
                sourceModel.CommitSha == first
                && sourceModel.Reference == "refs/heads/main"
                && !sourceModel.IsContentsLoading);
            await ClickTreeRowAsync(driver, sourceWindow, sourceModel, "a.txt");

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.Session.Runner.StartGate = gate.Task;
            var switchRef = sourceModel.SelectReferenceAsync(BrowserReference.Snapshot(first));
            await ClickCommitFileMenuItemAsync(driver, tab, "b.txt");
            await driver.WaitForAsync(() =>
                snapshotModel.SelectedRow?.Path == "b.txt" && snapshotModel.DetailMode == BrowserDetailMode.History);

            tab.Session.Runner.StartGate = Task.CompletedTask;
            gate.SetResult();
            await switchRef.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(2, Browsers().Count);
            Assert.Equal("b.txt", snapshotModel.SelectedRow?.Path);
            Assert.Equal("refs/heads/main", sourceModel.Reference);
            Assert.Equal("a.txt", sourceModel.SelectedRow?.Path);
        });
    }

    [Fact]
    public async Task FailedNavigation_KeepsTheErrorAndPane()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
            using var host = new NoHost();
            using var model = new RepoBrowserViewModel(
                session,
                new RepoTreeCache(),
                host,
                "repo",
                "refs/heads/missing");
            await model.InitializeAsync();
            var window = new RepoBrowserWindow(model, BrowserWindowState.Default, 0, _ => { });
            window.Show();
            await driver.WaitForAsync(() => window.IsVisible);
            var error = model.Banner;
            Assert.False(model.IsAvailable);
            Assert.Contains("not found", error, StringComparison.Ordinal);

            var request = new BrowserNavigationRequest(
                BrowserReference.Named("refs/heads/missing"),
                "a.txt",
                TreeEntryKind.Blob,
                BrowserDetailMode.History,
                1);
            var result = await window.SelectRequestAsync(request, CancellationToken.None);

            Assert.Equal(BrowserPathSelection.Failed, result);
            Assert.Equal(BrowserDetailMode.Contents, model.DetailMode);
            Assert.Equal(error, model.Banner);
            window.Close();
            await driver.ConfirmCloseAsync(window);
            await driver.WaitForAsync(() => !window.IsVisible);
        });
    }

    [Fact]
    public async Task RequestsDuringInitialization_ApplyOnlyTheLatestPath()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("b.txt", "one\n");
        repo.WriteFile("c.txt", "one\n");
        repo.Commit("First");
        var commit = Head(repo);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.SetRefreshMode(RefreshMode.Paused);
            await SelectCommitFileAsync(driver, tab, "a.txt");
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.Session.Runner.StartGate = gate.Task;
            driver.Find<ListBox>("CommitFilesList").RaiseEvent(new ContextRequestedEventArgs());
            var item = await FindMenuItemAsync(driver, driver.Window, "File history at this commit in Browse files");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await driver.WaitForAsync(() => Browsers().Count == 1);
            var browser = Browsers().Single();
            var model = Assert.IsType<RepoBrowserViewModel>(browser.DataContext);
            var selectedPaths = new List<string>();
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(RepoBrowserViewModel.SelectedRow) && model.SelectedRow is { } row)
                {
                    selectedPaths.Add(row.Path);
                }
            };
            await ClickCommitFileMenuItemAsync(driver, tab, "b.txt");
            await ClickCommitFileMenuItemAsync(driver, tab, "c.txt");
            Assert.True(model.CommitSha.Length == 0);

            tab.Session.Runner.StartGate = Task.CompletedTask;
            gate.SetResult();

            await driver.WaitForAsync(() =>
                model.CommitSha == commit
                && model.SelectedRow?.Path == "c.txt"
                && model.DetailMode == BrowserDetailMode.History
                && model.History is { IsLoading: false, Header: "History: c.txt (file)" });
            Assert.Equal(["c.txt"], selectedPaths);
        });
    }

    [Fact]
    public async Task ReuseRequest_DuringRefSwitch_RoutesToWindowForRequestedRef()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("b.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.Branch("side");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.SetRefreshMode(RefreshMode.Paused);
            await ClickCommitFileMenuItemAsync(driver, tab, "a.txt");
            await driver.WaitForAsync(() => Browsers().Count == 1);
            var browser = Browsers().Single();
            var model = Assert.IsType<RepoBrowserViewModel>(browser.DataContext);
            await driver.WaitForAsync(() =>
                model.CommitSha == first
                && model.SelectedRow?.Path == "a.txt"
                && model.DetailMode == BrowserDetailMode.History
                && model.History is { IsLoading: false });

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.Session.Runner.StartGate = gate.Task;
            WindowDriver.Click(browser.FindControl<Button>("RefPickerButton")!);
            var input = browser.FindControl<TextBox>("RefInput")!;
            await driver.WaitForAsync(() => input.IsFocused);
            input.Text = "refs/heads/side";
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await ClickCommitFileMenuItemAsync(driver, tab, "b.txt");

            tab.Session.Runner.StartGate = Task.CompletedTask;
            gate.SetResult();

            await driver.WaitForAsync(() => Browsers().Count == 2);
            var requested = Browsers().Single(window => !ReferenceEquals(window, browser));
            var requestedModel = Assert.IsType<RepoBrowserViewModel>(requested.DataContext);
            await driver.WaitForAsync(() => model.Reference == "refs/heads/side");
            await driver.WaitForAsync(() =>
                requestedModel.CommitSha == first
                && requestedModel.SelectedRow?.Path == "b.txt"
                && requestedModel.DetailMode == BrowserDetailMode.History
                && requestedModel.History is { IsLoading: false });
            Assert.Equal("a.txt", model.SelectedRow?.Path);
            Assert.Equal(first, requestedModel.Reference);
        });
    }

    private static string Head(TempRepo repo) => repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

    private static IClassicDesktopStyleApplicationLifetime Desktop() =>
        Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(Avalonia.Application.Current?.ApplicationLifetime);

    private static IReadOnlyList<RepoBrowserWindow> Browsers() => Desktop().Windows.OfType<RepoBrowserWindow>().ToList();

    private static async Task SelectCommitAsync(WindowDriver driver, string subject)
    {
        var tab = driver.Tab;
        var list = driver.Find<ListBox>("HistoryList");
        await driver.WaitForAsync(() => list.GetRealizedContainers().OfType<ListBoxItem>()
            .Any(row => row.DataContext is HistoryRow item && item.Subject == subject));
        var container = list.GetRealizedContainers().OfType<ListBoxItem>()
            .Single(row => row.DataContext is HistoryRow item && item.Subject == subject);
        WindowDriver.Click(container);
        await driver.WaitForAsync(() =>
            tab.CommitDetails.SelectedCommit?.Subject == subject
            && !tab.CommitDetails.IsCommitFilesStale
            && tab.CommitDetails.CommitFileRows is not null);
    }

    private static async Task ClickCommitFileMenuItemAsync(WindowDriver driver, RepoTabViewModel tab, string path)
    {
        await SelectCommitFileAsync(driver, tab, path);
        driver.Find<ListBox>("CommitFilesList").RaiseEvent(new ContextRequestedEventArgs());
        var item = await FindMenuItemAsync(driver, driver.Window, "File history at this commit in Browse files");
        Assert.True(item.IsEnabled);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    private static async Task SelectCommitFileAsync(WindowDriver driver, RepoTabViewModel tab, string path)
    {
        await driver.WaitForAsync(() =>
            !tab.CommitDetails.IsCommitFilesStale
            && tab.CommitDetails.CommitFileRows is { } rows
            && rows.Cast<ITreeRow>().OfType<CommitFileRow>().Any(item => item.File.Path == path));
        var row = tab.CommitDetails.CommitFileRows!.Cast<ITreeRow>().OfType<CommitFileRow>().Single(item => item.File.Path == path);
        tab.CommitDetails.SelectCommitRows([row]);
        await driver.WaitForAsync(() =>
            tab.CommitDetails.SelectedCommitRows.Count == 1
            && tab.CommitDetails.SelectedCommitRows[0] is CommitFileRow selected
            && selected.File.Path == path);
    }

    private static async Task<MenuItem> FindMenuItemAsync(WindowDriver driver, Control owner, string header)
    {
        MenuItem? found = null;
        await driver.WaitForAsync(
            () =>
            {
                found = owner.GetVisualDescendants().OfType<MenuItem>()
                    .LastOrDefault(item => Equals(item.Header, header));
                return found is not null;
            },
            () => $"{header} menu item");
        return found!;
    }

    private static async Task<(RepoBrowserWindow Browser, RepoBrowserViewModel Model)> OpenBrowserAsync(WindowDriver driver)
    {
        driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
        RepoBrowserWindow? browser = null;
        await driver.WaitForAsync(() => (browser = Browsers().SingleOrDefault()) is { IsActive: true });
        var model = Assert.IsType<RepoBrowserViewModel>(browser!.DataContext);
        await driver.WaitForAsync(() => model.CommitSha.Length > 0 && !model.IsContentsLoading);
        return (browser, model);
    }

    private sealed class NoHost : IRepoBrowserHost, IDisposable
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public void Dispose()
        {
            _ = RefsChanged;
            _ = Closed;
        }
    }

    private static async Task ClickTreeRowAsync(
        WindowDriver driver,
        RepoBrowserWindow browser,
        RepoBrowserViewModel model,
        string name)
    {
        var list = browser.FindControl<ListBox>("TreeList")!;
        await driver.WaitForAsync(() => model.Rows.Cast<RepoTreeRow>().Any(row => row.Name == name));
        var row = model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == name);
        list.ScrollIntoView(row);
        list.UpdateLayout();
        var container = Assert.IsType<ListBoxItem>(list.ContainerFromItem(row));
        WindowDriver.Click(container);
        await driver.WaitForAsync(() => ReferenceEquals(model.SelectedRow, row) || model.SelectedRow?.Path == row.Path);
    }
}
