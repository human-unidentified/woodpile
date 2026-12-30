using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Storage;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RepoBrowserHistoryWindowTests(HeadlessApp app)
{
    private const string FirstParentToolTip =
        "Follow only first parents at merges [--first-parent]. The default path history can omit merges and changes that do not affect the resulting path.";

    [Fact]
    public async Task HistoryTab_FocusSelectionKeysTabAndNoOpEnterDoubleClick()
    {
        using var repo = new TempRepo();
        for (var i = 1; i <= 12; i++)
        {
            repo.WriteFile("a.txt", $"line {i}\n");
            repo.Commit($"Commit {i}");
        }

        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 12);
            var historyView = browser.FindControl<RepoHistoryView>("HistoryView")!;
            var tree = browser.FindControl<ListBox>("TreeList")!;
            browser.Height = browser.MinHeight;
            browser.UpdateLayout();
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History && model.History is { Entries.Count: 12, IsLoading: false });
            var history = model.History!;
            var list = HistoryListOf(browser);
            await driver.WaitForAsync(() => historyView.IsEffectivelyVisible && history.SelectedEntries.Count == 1 &&
                                          history.DiffLines is not null && IsFocusInside(historyView, browser));
            Assert.False(tree.IsKeyboardFocusWithin);
            Assert.StartsWith("Changes in a.txt (file): ", history.DiffHeader);

            var entries = history.Entries.ToArray();
            var row = await RowContainerAsync(driver, list, entries[2]);
            WindowDriver.Click(row);
            await driver.WaitForAsync(() => history.SelectedEntries.Count == 1 &&
                                          history.SelectedEntries[0].Sha == entries[2].Sha &&
                                          history.DiffHeader.Contains(entries[2].ShortSha, StringComparison.Ordinal));
            Assert.True(list.IsKeyboardFocusWithin);

            WindowDriver.Press(browser, PhysicalKey.ArrowDown);
            await driver.WaitForAsync(() => history.SelectedEntries.Count == 1 &&
                                          history.SelectedEntries[0].Sha == entries[3].Sha);
            Assert.True(list.IsKeyboardFocusWithin);
            WindowDriver.Press(browser, PhysicalKey.ArrowUp);
            await driver.WaitForAsync(() => history.SelectedEntries[0].Sha == entries[2].Sha);
            WindowDriver.Press(browser, PhysicalKey.Home);
            await driver.WaitForAsync(() => history.SelectedEntries[0].Sha == entries[0].Sha);
            WindowDriver.Press(browser, PhysicalKey.End);
            await driver.WaitForAsync(() => history.SelectedEntries[0].Sha == entries[^1].Sha);
            WindowDriver.Press(browser, PhysicalKey.PageUp);
            await driver.WaitForAsync(() => history.SelectedEntries[0].Sha != entries[^1].Sha);

            WindowDriver.Click(await RowContainerAsync(driver, list, entries[1]));
            await driver.WaitForAsync(() => history.SelectedEntries.Count == 1 &&
                                          history.SelectedEntries[0].Sha == entries[1].Sha);
            ClickWithModifiers(await RowContainerAsync(driver, list, entries[3]), WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => history.SelectedEntries.Count == 2 &&
                                          history.DiffHeader.StartsWith("Compare a.txt (file): ", StringComparison.Ordinal));
            Assert.StartsWith("Compare a.txt (file): ", history.DiffHeader);
            Assert.Equal($"2 selected: {entries[3].ShortSha} \u2192 {entries[1].ShortSha}", history.SelectionSummary);
            Assert.True(list.IsKeyboardFocusWithin);

            WindowDriver.Click(await RowContainerAsync(driver, list, entries[0]));
            await driver.WaitForAsync(() => history.SelectedEntries.Count == 1 &&
                                          history.SelectedEntries[0].Sha == entries[0].Sha);
            ClickWithModifiers(await RowContainerAsync(driver, list, entries[2]), RawInputModifiers.Shift);
            await driver.WaitForAsync(() => history.SelectedEntries.Count == 3);
            Assert.Equal("Select one commit for diff or two to compare.", history.DiffHeader);
            Assert.Null(history.DiffLines);

            WindowDriver.Click(await RowContainerAsync(driver, list, entries[1]));
            await driver.WaitForAsync(() => history.SelectedEntries.Count == 1 &&
                                          history.SelectedEntries[0].Sha == entries[1].Sha &&
                                          history.DiffLines is not null);
            var before = history.SelectedEntries[0].Sha;
            var beforeHeader = history.DiffHeader;
            var beforeLines = history.DiffLines;
            WindowDriver.Press(browser, PhysicalKey.Enter);
            WindowDriver.Click(await RowContainerAsync(driver, list, entries[1]), times: 2);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(BrowserDetailMode.History, model.DetailMode);
            Assert.Equal(before, Assert.Single(history.SelectedEntries).Sha);
            Assert.Equal(beforeHeader, history.DiffHeader);
            Assert.Same(beforeLines, history.DiffLines);
            Assert.Single(Application.Current!.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
                ? desktop.Windows.OfType<RepoBrowserWindow>()
                : []);

            WindowDriver.Click(await RowContainerAsync(driver, list, entries[1]));
            await driver.WaitForAsync(() => list.IsKeyboardFocusWithin);
            WindowDriver.Press(browser, PhysicalKey.Tab);
            await driver.WaitForAsync(() => !list.IsKeyboardFocusWithin);
            Assert.True(historyView.IsEffectivelyVisible);

            WindowDriver.Press(browser, PhysicalKey.Digit1, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Contents && !model.IsContentsLoading && model.HasContentsLines);
            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History && IsFocusInside(historyView, browser));
        });
    }

    [Fact]
    public async Task History_RenameFolderNoticeAndFirstParent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("dir/old.txt", "one\n");
        repo.Commit("One");
        repo.Run("mv", "dir/old.txt", "dir/new.txt");
        repo.Commit("Rename");
        repo.WriteFile("dir/new.txt", "two\n");
        repo.Commit("Two");

        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 3);
            await ClickTreeRowAsync(driver, browser, model, "dir");
            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History && model.History is { Entries.Count: 3, IsLoading: false });
            var history = model.History!;
            var historyView = browser.FindControl<RepoHistoryView>("HistoryView")!;
            var folderNotice = historyView.GetVisualDescendants().OfType<TextBlock>()
                .Single(block => block.Text == model.HistoryFolderNotice);
            Assert.True(folderNotice.IsEffectivelyVisible);
            Assert.Equal("Includes changes in subfolders. History of a folder does not follow renames.", model.HistoryFolderNotice);

            await model.SelectPathAsync("dir/new.txt");
            await driver.WaitForAsync(() => model.SelectedRow?.Path == "dir/new.txt" &&
                                          model.History is { Entries.Count: 3, IsLoading: false });
            history = model.History!;
            var rename = history.Entries.Single(entry => entry.IsRenamed);
            Assert.Equal("dir/old.txt \u2192 dir/new.txt", rename.PathDisplay);
            var list = HistoryListOf(browser);
            var container = await RowContainerAsync(driver, list, rename);
            var pathText = container.GetVisualDescendants().OfType<TextBlock>()
                .Single(block => block.Text == rename.PathDisplay);
            Assert.True(pathText.IsEffectivelyVisible);
            Assert.Equal(rename.PathToolTip, ToolTip.GetTip(pathText));
            Assert.Equal("dir/old.txt \u2192 dir/new.txt", ToolTip.GetTip(pathText));

            var checkBox = historyView.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => Equals(box.Content, "First-parent"));
            Assert.True(checkBox.IsEffectivelyVisible);
            var tipOwner = checkBox.GetVisualAncestors().OfType<Border>().First();
            Assert.Equal(FirstParentToolTip, ToolTip.GetTip(tipOwner));
            var label = checkBox.GetVisualDescendants().OfType<TextBlock>()
                .Single(block => block.Text == "First-parent");
            var reloaded = false;
            history.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FileHistoryViewModel.IsLoading) && history.IsLoading)
                {
                    reloaded = true;
                }
            };
            WindowDriver.Click(label);
            await driver.WaitForAsync(() => model.HistoryFirstParent);
            await driver.WaitForAsync(() => reloaded && !history.IsLoading && history.Header == "History: dir/new.txt (file)");
            WindowDriver.Click(checkBox);
            await driver.WaitForAsync(() => !model.HistoryFirstParent);
        });
    }

    [Fact]
    public async Task History_F5RestoresSelectionScrollAndFocus_AndDoesNotStealTreeFocus()
    {
        using var repo = new TempRepo();
        for (var i = 1; i <= 25; i++)
        {
            repo.WriteFile("a.txt", $"line {i}\n");
            repo.Commit($"Commit {i}");
        }

        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 25);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History && model.History is { Entries.Count: 25, IsLoading: false });
            var history = model.History!;
            var list = HistoryListOf(browser);
            browser.Height = browser.MinHeight;
            browser.UpdateLayout();
            await driver.WaitForAsync(() => list.Scroll is { Extent.Height: > 0 } scroll &&
                                          scroll.Extent.Height > scroll.Viewport.Height + 100);
            var scroll = list.Scroll!;
            scroll.Offset = new Vector(0, scroll.Extent.Height / 2);
            browser.UpdateLayout();
            await driver.WaitForAsync(() => history.FirstVisibleEntry?.Invoke() is { } place && place.Offset <= 0.5);
            browser.UpdateLayout();
            var before = history.FirstVisibleEntry!.Invoke()!;
            Assert.True(before.Index > 0);

            var visible = list.GetRealizedContainers().OfType<ListBoxItem>()
                .Where(item => item.DataContext is FileHistoryEntry && item.Bounds.Height > 0
                    && item.TranslatePoint(default, list) is { } point
                    && point.Y >= 0 && point.Y + item.Bounds.Height <= scroll.Viewport.Height)
                .OrderBy(item => item.TranslatePoint(default, list)?.Y ?? 0)
                .ToList();
            Assert.True(visible.Count >= 3);
            WindowDriver.Click(visible[1]);
            ClickWithModifiers(visible[2], WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => history.SelectedEntries.Count == 2);
            var selected = history.SelectedEntries.Select(entry => entry.Sha).ToArray();
            await driver.WaitForAsync(() => list.IsKeyboardFocusWithin);
            before = history.FirstVisibleEntry!.Invoke()!;
            Assert.True(before.Index > 0);

            repo.WriteFile("a.txt", "new line\n");
            repo.Commit("Newest");
            WindowDriver.Press(browser, PhysicalKey.F5);
            await driver.WaitForAsync(() => history.Entries.Count == 26 && !history.IsLoading &&
                                          history.SelectedEntries.Count == 2 &&
                                          history.SelectedEntries.Select(entry => entry.Sha).SequenceEqual(selected) &&
                                          history.DiffHeader.StartsWith("Compare a.txt (file): ", StringComparison.Ordinal));
            await driver.WaitForAsync(() => history.FirstVisibleEntry?.Invoke() is { } after &&
                                          after.Sha == before.Sha && Math.Abs(after.Offset - before.Offset) <= 2.0,
                () => $"before: {before}, after: {history.FirstVisibleEntry?.Invoke()}, scroll: {scroll.Offset}");
            await driver.WaitForAsync(() => list.IsKeyboardFocusWithin,
                () => $"focused: {WindowDriver.Describe(browser.FocusManager?.GetFocusedElement())}");
            Assert.True(history.FirstVisibleEntry!.Invoke()!.Index > 0);

            var tree = browser.FindControl<ListBox>("TreeList")!;
            var row = model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == "a.txt");
            tree.ScrollIntoView(row);
            tree.UpdateLayout();
            var treeItem = Assert.IsType<ListBoxItem>(tree.ContainerFromItem(row));
            Assert.True(treeItem.Focus());
            await driver.WaitForAsync(() => tree.IsKeyboardFocusWithin);
            var reloaded = false;
            history.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FileHistoryViewModel.IsLoading) && history.IsLoading)
                {
                    reloaded = true;
                }
            };
            WindowDriver.Press(browser, PhysicalKey.F5);
            await driver.WaitForAsync(() => reloaded && !history.IsLoading && history.Entries.Count == 26);
            await driver.WaitForAsync(() => tree.IsKeyboardFocusWithin,
                () => $"focused: {WindowDriver.Describe(browser.FocusManager?.GetFocusedElement())}");
            Assert.False(IsFocusInside(browser.FindControl<RepoHistoryView>("HistoryView")!, browser));
        });
    }

    [Fact]
    public async Task History_F5DoesNotRestoreTreeFocusAfterUserMovesFocus()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("One");
        await app.RunAsync(async driver =>
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gateRefresh = false;
            var ops = new RepoTreeOps(repo.Runner);
            async Task<string> Resolve(string value, CancellationToken token)
            {
                if (gateRefresh)
                {
                    started.TrySetResult();
                    await release.Task.WaitAsync(token);
                }

                return await ops.ResolveCommitAsync(repo.RepoPath, value, token);
            }

            var browser = await OpenControlledBrowserAsync(driver, repo, resolve: Resolve);
            try
            {
                await ClickTreeRowAsync(driver, browser.Window, browser.Model, "a.txt");
                var tree = browser.Window.FindControl<ListBox>("TreeList")!;
                await driver.WaitForAsync(() => tree.IsKeyboardFocusWithin);
                gateRefresh = true;
                WindowDriver.Press(browser.Window, PhysicalKey.F5);
                await driver.WaitForAsync(() => started.Task.IsCompleted);
                var button = browser.Window.FindControl<Button>("RefPickerButton")!;
                Assert.True(button.Focus());
                var reset = false;
                browser.Model.Rows.CollectionChanged += (_, e) => reset |= e.Action == NotifyCollectionChangedAction.Reset;
                release.TrySetResult();
                await driver.WaitForAsync(() => reset);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.True(button.IsKeyboardFocusWithin);
                Assert.False(tree.IsKeyboardFocusWithin);
            }
            finally
            {
                release.TrySetResult();
                await browser.CloseAsync(driver);
            }
        });
    }

    [Fact]
    public async Task History_F5KeepsTreeFocusAfterUserSelectsAnotherRow()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("b.txt", "two\n");
        repo.Commit("One");
        await app.RunAsync(async driver =>
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gateRefresh = false;
            var ops = new RepoTreeOps(repo.Runner);
            async Task<string> Resolve(string value, CancellationToken token)
            {
                if (gateRefresh)
                {
                    started.TrySetResult();
                    await release.Task.WaitAsync(token);
                }

                return await ops.ResolveCommitAsync(repo.RepoPath, value, token);
            }

            var browser = await OpenControlledBrowserAsync(driver, repo, resolve: Resolve);
            try
            {
                var tree = browser.Window.FindControl<ListBox>("TreeList")!;
                await ClickTreeRowAsync(driver, browser.Window, browser.Model, "a.txt");
                await driver.WaitForAsync(() => tree.IsKeyboardFocusWithin);
                gateRefresh = true;
                WindowDriver.Press(browser.Window, PhysicalKey.F5);
                await driver.WaitForAsync(() => started.Task.IsCompleted);
                await ClickTreeRowAsync(driver, browser.Window, browser.Model, "b.txt");
                await driver.WaitForAsync(() => tree.IsKeyboardFocusWithin && browser.Model.SelectedRow?.Name == "b.txt");
                var reset = false;
                browser.Model.Rows.CollectionChanged += (_, e) =>
                {
                    if (e.Action == NotifyCollectionChangedAction.Reset)
                    {
                        // The reset can detach the focused row before focus is restored.
                        browser.Window.Focus();
                        reset = true;
                    }
                };
                release.TrySetResult();
                await driver.WaitForAsync(() => reset);
                await driver.WaitForAsync(() => tree.IsKeyboardFocusWithin,
                    () => $"focused: {WindowDriver.Describe(browser.Window.FocusManager?.GetFocusedElement())}");
                Assert.Equal("b.txt", browser.Model.SelectedRow?.Name);
            }
            finally
            {
                release.TrySetResult();
                await browser.CloseAsync(driver);
            }
        });
    }

    [Fact]
    public async Task History_AutomaticRefreshKeepsTreeFocus()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("One");
        await app.RunAsync(async driver =>
        {
            var browser = await OpenControlledBrowserAsync(driver, repo);
            try
            {
                var tree = browser.Window.FindControl<ListBox>("TreeList")!;
                await ClickTreeRowAsync(driver, browser.Window, browser.Model, "a.txt");
                await driver.WaitForAsync(() => tree.IsKeyboardFocusWithin);
                var reset = false;
                browser.Model.Rows.CollectionChanged += (_, e) => reset |= e.Action == NotifyCollectionChangedAction.Reset;

                browser.Host.RaiseRefsChanged();

                await driver.WaitForAsync(() => reset);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.True(tree.IsKeyboardFocusWithin, WindowDriver.Describe(browser.Window.FocusManager?.GetFocusedElement()));
            }
            finally
            {
                await browser.CloseAsync(driver);
            }
        });
    }

    [Fact]
    public async Task History_HiddenIsNotTabbableAndF7Ignored_ThenReturnsWithData()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\ntwo\n");
        repo.Commit("One");
        repo.WriteFile("a.txt", "one\nthree\n");
        repo.Commit("Two");

        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 2);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History && model.History is { Entries.Count: 2, IsLoading: false } &&
                                          model.History.SelectedEntries.Count == 1 && model.History.DiffLines is not null);
            var history = model.History!;
            var historyView = browser.FindControl<RepoHistoryView>("HistoryView")!;
            var diffView = historyView.GetVisualDescendants().OfType<DiffViewControl>().Single();
            var diff = model.Diff;
            var original = diffView.Lines;
            var header = history.DiffHeader;
            var selected = history.SelectedEntries.Select(entry => entry.Sha).ToArray();

            WindowDriver.Press(browser, PhysicalKey.Digit1, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Contents && !model.IsContentsLoading &&
                                          model.HasContentsLines && !historyView.IsEffectivelyVisible);
            Assert.False(historyView.IsEffectivelyVisible);
            Assert.DoesNotContain(historyView.GetVisualDescendants().OfType<Control>(),
                control => control.Focusable && control.IsEffectivelyVisible);
            WindowDriver.Press(browser, PhysicalKey.F7);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(header, history.DiffHeader);
            Assert.Same(original, diffView.Lines);
            Assert.Equal(selected, history.SelectedEntries.Select(entry => entry.Sha));

            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History && historyView.IsEffectivelyVisible &&
                                          IsFocusInside(historyView, browser));
            await driver.WaitForAsync(() => history.SelectedEntries.Count == 1 && history.DiffLines is not null);
            Assert.Equal(header, history.DiffHeader);
            Assert.Equal(selected, history.SelectedEntries.Select(entry => entry.Sha));
        });
    }

    [Fact]
    public async Task History_LoadingFocusCancelledByNodeChange()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("b.txt", "two\n");
        repo.Commit("One");
        await app.RunAsync(async driver =>
        {
            var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            IAsyncEnumerable<FileHistoryCommit> Source(PathHistoryQuery query, CancellationToken token) =>
                GatedHistoryAsync(release.Task, head, query, token);
            var browser = await OpenControlledBrowserAsync(driver, repo, historySource: Source);
            try
            {
                var model = browser.Model;
                var historyView = browser.Window.FindControl<RepoHistoryView>("HistoryView")!;
                var statusArea = historyView.FindControl<Grid>("StatusArea")!;
                var list = HistoryListOf(browser.Window);
                var tree = browser.Window.FindControl<ListBox>("TreeList")!;
                await ClickTreeRowAsync(driver, browser.Window, model, "a.txt");
                WindowDriver.Press(browser.Window, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
                await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History && model.History is { IsLoading: true, Entries.Count: 0 } &&
                                              historyView.IsEffectivelyVisible && statusArea.IsFocused);
                Assert.False(tree.IsKeyboardFocusWithin);
                Assert.True(statusArea.IsEffectivelyVisible);
                Assert.False(list.IsKeyboardFocusWithin);
                Assert.True(IsFocusInside(historyView, browser.Window));

                // A new node is a user action; the old pending focus must not come back after the gate opens.
                await ClickTreeRowAsync(driver, browser.Window, model, "b.txt");
                await driver.WaitForAsync(() => tree.IsKeyboardFocusWithin);
                release.TrySetResult();
                await driver.WaitForAsync(() => model.History is { Entries.Count: 1, IsLoading: false });
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.True(tree.IsKeyboardFocusWithin);
                Assert.False(IsFocusInside(historyView, browser.Window));
            }
            finally
            {
                await browser.CloseAsync(driver);
            }
        });
    }

    [Fact]
    public async Task History_SecondBatchAddRange_ListBoxAcceptsAllRows()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("One");
        await app.RunAsync(async driver =>
        {
            const int count = 250;
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async IAsyncEnumerable<FileHistoryCommit> Source(
                PathHistoryQuery query, [EnumeratorCancellation] CancellationToken token)
            {
                await release.Task.WaitAsync(token);
                for (var i = 0; i < count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    yield return HistoryCommit(i.ToString("x40", CultureInfo.InvariantCulture), $"Commit {i}", query.Path);
                }

                await Task.CompletedTask;
            }

            var browser = await OpenControlledBrowserAsync(
                driver,
                repo,
                historySource: Source,
                commitDiff: static (_, _, _, _, _, _) =>
                    Task.FromResult(new BoundedDiffResult(BoundedDiffStatus.Complete, [])));
            try
            {
                var model = browser.Model;
                var list = HistoryListOf(browser.Window);
                await ClickTreeRowAsync(driver, browser.Window, model, "a.txt");
                WindowDriver.Press(browser.Window, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
                await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History && model.History is { IsLoading: true, Entries.Count: 0 });
                var history = model.History!;
                var addIndexes = new List<int>();
                history.Entries.CollectionChanged += (_, e) =>
                {
                    if (e.Action == NotifyCollectionChangedAction.Add)
                    {
                        addIndexes.Add(e.NewStartingIndex);
                    }
                };
                release.TrySetResult();
                await driver.WaitForAsync(() => history is { Entries.Count: count, IsLoading: false, HasReachedEnd: true });
                Assert.Contains(addIndexes, index => index > 0);
                Assert.Equal(count, list.ItemCount);
                var last = history.Entries[^1];
                list.ScrollIntoView(last);
                list.UpdateLayout();
                await driver.WaitForAsync(() => list.ContainerFromItem(last) is ListBoxItem);
            }
            finally
            {
                release.TrySetResult();
                await browser.CloseAsync(driver);
            }
        });
    }

    [Fact]
    public async Task History_RetryAndSelectFirstCommit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("One");
        repo.WriteFile("a.txt", "two\n");
        repo.Commit("Two");
        await app.RunAsync(async driver =>
        {
            var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
            var previous = repo.Run("rev-parse", "HEAD~1").StandardOutput.Trim();
            var attempts = 0;
            async IAsyncEnumerable<FileHistoryCommit> Source(
                PathHistoryQuery query, [EnumeratorCancellation] CancellationToken token)
            {
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    await Task.Yield();
                    throw new InvalidOperationException("controlled failure");
                }

                await Task.Yield();
                token.ThrowIfCancellationRequested();
                yield return HistoryCommit(head, "Two", "a.txt");
                yield return HistoryCommit(previous, "One", "a.txt");
            }

            var browser = await OpenControlledBrowserAsync(driver, repo, historySource: Source);
            try
            {
                var model = browser.Model;
                var historyView = browser.Window.FindControl<RepoHistoryView>("HistoryView")!;
                await ClickTreeRowAsync(driver, browser.Window, model, "a.txt");
                WindowDriver.Press(browser.Window, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
                await driver.WaitForAsync(() => model.History is { CanRetry: true } history && history.Entries.Count == 0);
                var history = model.History!;
                var retry = historyView.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Retry"));
                await driver.WaitForAsync(() => retry.IsEffectivelyVisible);
                WindowDriver.Click(retry);
                await driver.WaitForAsync(() => history.Entries.Count == 2 && !history.IsLoading && !history.CanRetry);

                await history.SetSelectionAsync([]);
                await driver.WaitForAsync(() => history.CanSelectFirst);
                var selectFirst = historyView.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, "Select first commit"));
                await driver.WaitForAsync(() => selectFirst.IsEffectivelyVisible);
                WindowDriver.Click(selectFirst);
                await driver.WaitForAsync(() => history.SelectedEntries.Count == 1 &&
                                              history.SelectedEntries[0].Sha == head &&
                                              history.DiffHeader.StartsWith("Changes in a.txt (file): ", StringComparison.Ordinal));
            }
            finally
            {
                await browser.CloseAsync(driver);
            }
        });
    }

    [Fact]
    public async Task History_OptimizeHintButton_AppearsCallsOptimizeAndHides()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("One");
        await app.RunAsync(async driver =>
        {
            var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            IAsyncEnumerable<FileHistoryCommit> Source(PathHistoryQuery query, CancellationToken token) =>
                GatedHistoryAsync(release.Task, head, query, token);
            var healthReads = 0;
            var optimizeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var finishOptimize = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var optimizeCalls = 0;
            var browser = await OpenControlledBrowserAsync(
                driver,
                repo,
                historySource: Source,
                readHealth: _ => Task.FromResult(Interlocked.Increment(ref healthReads) == 1
                    ? new RepositoryHealth(false, false, true, false)
                    : new RepositoryHealth(false, false, true, true)),
                optimize: async () =>
                {
                    Interlocked.Increment(ref optimizeCalls);
                    optimizeStarted.TrySetResult();
                    await finishOptimize.Task;
                });
            try
            {
                var model = browser.Model;
                var historyView = browser.Window.FindControl<RepoHistoryView>("HistoryView")!;
                await ClickTreeRowAsync(driver, browser.Window, model, "a.txt");
                WindowDriver.Press(browser.Window, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
                await driver.WaitForAsync(() => model.History is { IsLoading: true } && model.ShowHistoryOptimizeHint);
                var optimize = historyView.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, "Optimize"));
                await driver.WaitForAsync(() => optimize.IsEffectivelyVisible && optimize.IsEffectivelyEnabled);
                WindowDriver.Click(optimize);
                await optimizeStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.False(model.CanOptimizeHistory);
                Assert.False(optimize.IsEffectivelyEnabled);
                finishOptimize.TrySetResult();
                await driver.WaitForAsync(() => optimizeCalls == 1 && !model.IsOptimizingHistory &&
                                              !model.ShowHistoryOptimizeHint && !optimize.IsEffectivelyVisible);
                Assert.Equal(2, healthReads);
                release.TrySetResult();
            }
            finally
            {
                finishOptimize.TrySetResult();
                release.TrySetResult();
                await browser.CloseAsync(driver);
            }
        });
    }

    [Fact]
    public async Task History_PageDownWithSlowDiff_ScrollsAndFocusesNewSelectionImmediately()
    {
        using var repo = new TempRepo();
        for (var i = 1; i <= 12; i++)
        {
            repo.WriteFile("a.txt", $"line {i}\n");
            repo.Commit($"Commit {i}");
        }

        await app.RunAsync(async driver =>
        {
            var diff = new HistoryDiffGate();
            var browser = await OpenControlledBrowserAsync(
                driver,
                repo,
                commitDiff: diff.Commit,
                comparisonDiff: diff.Compare);
            HistoryDiffGate.HeldCall? firstHold = null;
            HistoryDiffGate.HeldCall? secondHold = null;
            try
            {
                var model = browser.Model;
                var historyView = browser.Window.FindControl<RepoHistoryView>("HistoryView")!;
                var list = HistoryListOf(browser.Window);
                await ClickTreeRowAsync(driver, browser.Window, model, "a.txt");
                WindowDriver.Press(browser.Window, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
                await driver.WaitForAsync(() =>
                    model.DetailMode == BrowserDetailMode.History
                    && model.History is
                    {
                        HasReachedEnd: true,
                        IsLoading: false,
                        SelectedEntries.Count: 1,
                        DiffLines.Count: > 0,
                    } history
                    && history.Entries.Count == 12
                    && !history.IsDiffOutdated
                    && historyView.IsEffectivelyVisible);
                var historyModel = model.History!;
                browser.Window.UpdateLayout();
                var selectedItem = await RowContainerAsync(driver, list, historyModel.SelectedEntries[0]);
                Assert.True(selectedItem.Focus());
                await driver.WaitForAsync(() => list.IsKeyboardFocusWithin);

                firstHold = diff.HoldNext();
                WindowDriver.Press(browser.Window, PhysicalKey.PageDown);
                await firstHold.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var firstEntry = Assert.Single(historyModel.SelectedEntries);
                Assert.NotEqual(historyModel.Entries[0].Sha, firstEntry.Sha);
                Assert.True(
                    IsRowFocusedAndVisible(browser.Window, list, firstEntry),
                    "The first PageDown must scroll and focus its row before the diff finishes.");

                secondHold = diff.HoldNext();
                WindowDriver.Press(browser.Window, PhysicalKey.PageDown);
                await secondHold.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var secondEntry = Assert.Single(historyModel.SelectedEntries);
                Assert.NotEqual(firstEntry.Sha, secondEntry.Sha);
                Assert.True(
                    IsRowFocusedAndVisible(browser.Window, list, secondEntry),
                    $"The second PageDown must move scroll and focus to the newer row while the first diff is pending. "
                    + $"focused={browser.Window.FocusManager?.GetFocusedElement()?.GetType().Name ?? "null"} "
                    + $"container={(list.ContainerFromItem(secondEntry) is Control ? "yes" : "no")} "
                    + $"listFocus={list.IsKeyboardFocusWithin} scroll={list.Scroll?.Offset.Y:F1}/{list.Scroll?.Extent.Height:F1} "
                    + $"selected={string.Join(",", historyModel.SelectedEntries.Select(entry => entry.Sha[^4..]))}");

                firstHold.Release("old");
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

                Assert.Equal(secondEntry.Sha, Assert.Single(historyModel.SelectedEntries).Sha);
                Assert.True(
                    IsRowFocusedAndVisible(browser.Window, list, secondEntry),
                    "The canceled older diff must not scroll or focus its row.");

                secondHold.Release("content new");
                await driver.WaitForAsync(() =>
                    historyModel is { DiffLines.Count: > 0 }
                    && !historyModel.IsDiffOutdated
                    && historyModel.DiffLines.Any(line => line.Text.Contains("content new", StringComparison.Ordinal)));
                Assert.Equal(secondEntry.Sha, Assert.Single(historyModel.SelectedEntries).Sha);
                Assert.True(IsRowFocusedAndVisible(browser.Window, list, secondEntry));
                Assert.True(historyView.IsEffectivelyVisible);
            }
            finally
            {
                firstHold?.Release("old");
                secondHold?.Release("new");
                await browser.CloseAsync(driver);
            }
        });
    }

    private static bool IsRowFocusedAndVisible(Window window, ListBox list, FileHistoryEntry entry)
    {
        if (list.ContainerFromItem(entry) is not ListBoxItem item || !item.IsEffectivelyVisible)
        {
            return false;
        }

        var focused = window.FocusManager?.GetFocusedElement() as Visual;
        var inside = false;
        for (var current = focused; current is not null; current = current.GetVisualParent())
        {
            if (ReferenceEquals(current, item))
            {
                inside = true;
                break;
            }
        }

        if (!inside)
        {
            return false;
        }

        var point = item.TranslatePoint(default, list);
        return point is { } offset
            && offset.Y >= -1
            && offset.Y + item.Bounds.Height <= list.Bounds.Height + 1;
    }

    [Fact]
    public async Task History_MinimumSizeKeepsListAndDiffUsable_AndSplitterChangesHeights()
    {
        using var repo = new TempRepo();
        for (var i = 1; i <= 6; i++)
        {
            repo.WriteFile("a.txt", $"line {i}\n");
            repo.Commit($"Commit {i}");
        }

        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 6);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History && model.History is { Entries.Count: 6, IsLoading: false } &&
                                          model.History.DiffLines is not null);
            var historyView = browser.FindControl<RepoHistoryView>("HistoryView")!;
            var list = HistoryListOf(browser);
            var splitter = historyView.GetVisualDescendants().OfType<GridSplitter>().Single();
            browser.Width = browser.MinWidth;
            browser.Height = browser.MinHeight;
            browser.UpdateLayout();
            await driver.WaitForAsync(() => browser.ClientSize == new Size(browser.MinWidth, browser.MinHeight));
            browser.UpdateLayout();
            var diff = historyView.GetVisualDescendants().OfType<DiffPane>().Single();
            Assert.True(list.Bounds.Height > 20, $"list height {list.Bounds.Height}");
            Assert.True(diff.Bounds.Height > 20, $"diff height {diff.Bounds.Height}");
            Assert.True(splitter.IsEffectivelyVisible);
            Assert.Equal(6, splitter.Bounds.Height);
            var historyBounds = historyView.Bounds.Width;
            foreach (var control in historyView.GetVisualDescendants().OfType<Control>()
                         .Where(control => control.IsEffectivelyVisible && control is Button or CheckBox))
            {
                var point = control.TranslatePoint(default, historyView);
                Assert.True(point.HasValue && point.Value.X >= -0.5 &&
                            point.Value.X + control.Bounds.Width <= historyBounds + 0.5,
                    $"{control.GetType().Name} is cut: {point} width {control.Bounds.Width} of {historyBounds}");
            }

            var beforeList = list.Bounds.Height;
            var beforeDiff = diff.Bounds.Height;
            var start = splitter.TranslatePoint(new Point(splitter.Bounds.Width / 2, splitter.Bounds.Height / 2), browser);
            Assert.True(start.HasValue);
            browser.MouseMove(start.Value);
            browser.MouseDown(start.Value, MouseButton.Left);
            browser.MouseMove(new Point(start.Value.X, start.Value.Y - 30));
            browser.MouseUp(new Point(start.Value.X, start.Value.Y - 30), MouseButton.Left);
            await driver.WaitForAsync(() => Math.Abs(list.Bounds.Height - beforeList) > 1 || Math.Abs(diff.Bounds.Height - beforeDiff) > 1);
            browser.MouseMove(default);
        });
    }

    private static ListBox HistoryListOf(RepoBrowserWindow browser) =>
        browser.FindControl<RepoHistoryView>("HistoryView")!.FindControl<ListBox>("HistoryList")!;
    private static async Task<ListBoxItem> RowContainerAsync(WindowDriver driver, ListBox list, object item)
    {
        list.ScrollIntoView(item);
        list.UpdateLayout();
        await driver.WaitForAsync(() => list.ContainerFromItem(item) is ListBoxItem);
        return Assert.IsType<ListBoxItem>(list.ContainerFromItem(item));
    }

    private static bool IsFocusInside(Control container, Window window)
    {
        var focused = window.FocusManager?.GetFocusedElement() as Visual;
        for (var current = focused; current is not null; current = current.GetVisualParent())
        {
            if (ReferenceEquals(current, container))
            {
                return true;
            }
        }

        return false;
    }

    private static void ClickWithModifiers(Control control, RawInputModifiers modifiers)
    {
        var window = WindowDriver.WindowOf(control);
        var point = WindowDriver.CenterOf(control);
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left, modifiers);
        window.MouseUp(point, MouseButton.Left, modifiers);
        window.MouseMove(default);
    }

    private static async IAsyncEnumerable<FileHistoryCommit> GatedHistoryAsync(
        Task gate,
        string sha,
        PathHistoryQuery query,
        [EnumeratorCancellation] CancellationToken token)
    {
        await gate.WaitAsync(token);
        token.ThrowIfCancellationRequested();
        yield return HistoryCommit(sha, "One", query.Path);
    }

    private static FileHistoryCommit HistoryCommit(string sha, string subject, string path) =>
        new(new Commit(sha, [], "Example Author", "author@example.com", DateTimeOffset.UnixEpoch, subject), path);

    private static async Task<(RepoBrowserWindow Browser, RepoBrowserViewModel Model)> OpenBrowserAsync(
        WindowDriver driver, TempRepo repo, int commits)
    {
        await driver.OpenAsync(repo, commits);
        driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
        RepoBrowserWindow? browser = null;
        await driver.WaitForAsync(() => (browser = FindBrowserOrDefault()) is { IsActive: true });
        var model = Assert.IsType<RepoBrowserViewModel>(browser!.DataContext);
        await driver.WaitForAsync(() => model.CommitSha.Length > 0 && !model.IsContentsLoading);
        return (browser, model);
    }

    private static async Task ClickTreeRowAsync(
        WindowDriver driver, RepoBrowserWindow browser, RepoBrowserViewModel model, string name)
    {
        var list = browser.FindControl<ListBox>("TreeList")!;
        var row = model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == name);
        list.ScrollIntoView(row);
        list.UpdateLayout();
        var container = Assert.IsType<ListBoxItem>(list.ContainerFromItem(row));
        WindowDriver.Click(container);
        await driver.WaitForAsync(() => ReferenceEquals(model.SelectedRow, row) || model.SelectedRow?.Path == row.Path);
    }

    private static async Task<ControlledBrowser> OpenControlledBrowserAsync(
        WindowDriver driver,
        TempRepo repo,
        Func<PathHistoryQuery, CancellationToken, IAsyncEnumerable<FileHistoryCommit>>? historySource = null,
        Func<CancellationToken, Task<RepositoryHealth>>? readHealth = null,
        Func<Task>? optimize = null,
        Func<string, string?, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? commitDiff = null,
        Func<string, string, string?, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? comparisonDiff = null,
        Func<string, CancellationToken, Task<string>>? resolve = null)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var ops = new RepoTreeOps(repo.Runner);
        var host = new ControlledHost();
        var observed = new List<Task>();
        var dispatcher = new AvaloniaUiDispatcher();
        var syntax = new SyntaxService(dispatcher, SyntaxLoader.Create(_ => { }), _ => { });
        var dependencies = new RepoBrowserDependencies(
            dispatcher, syntax, new DiffDisplayViewModel(), optimize ?? (() => Task.CompletedTask));
        var model = new RepoBrowserViewModel(
            session, new RepoTreeCache(), host, "harbor", BrowserReference.Named("refs/heads/main"),
            _ => true,
            resolve ?? ((value, token) => ops.ResolveCommitAsync(session.RepoPath, value, token)),
            (treeish, token) => ops.ListAsync(session.RepoPath, treeish, token),
            describeError: (summary, _) => summary,
            observeChild: task =>
            {
                lock (observed)
                {
                    observed.Add(task);
                }
            },
            dependencies: dependencies,
            historySource: historySource,
            readHealth: readHealth,
            commitDiff: commitDiff,
            comparisonDiff: comparisonDiff);
        var window = new RepoBrowserWindow(model, BrowserWindowState.Default, 0, _ => { });
        window.Show();
        window.Activate();
        await driver.WaitForAsync(() => window.IsVisible && window.IsActive);
        await model.InitializeAsync();
        await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsEntries);
        return new ControlledBrowser(window, model, host, observed);
    }

    private static RepoBrowserWindow? FindBrowserOrDefault() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.OfType<RepoBrowserWindow>().SingleOrDefault()
            : null;

    private sealed class ControlledHost : IRepoBrowserHost
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public bool HasSubscribers => RefsChanged is not null || Closed is not null;

        public void RaiseRefsChanged() => RefsChanged?.Invoke();
    }

    private sealed class ControlledBrowser(
        RepoBrowserWindow window,
        RepoBrowserViewModel model,
        ControlledHost host,
        List<Task> observed)
    {
        public RepoBrowserWindow Window { get; } = window;

        public RepoBrowserViewModel Model { get; } = model;

        public ControlledHost Host { get; } = host;

        public async Task CloseAsync(WindowDriver driver)
        {
            if (Window.IsVisible)
            {
                Window.Close();
                await driver.ConfirmCloseAsync(Window);
            }

            await driver.WaitForAsync(() => !Window.IsVisible && !Host.HasSubscribers);
            Task[] pending;
            lock (observed)
            {
                pending = [.. observed];
            }

            await Task.WhenAll(pending);
        }
    }
}
