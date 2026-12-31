using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RepoBrowserBlameWindowTests(HeadlessApp app)
{
    private const string ReturnToolTip = "Return to the previous selection and scroll position";

    [Fact]
    public async Task BlameEnter_OpensHistoryEntry_AndHidesReturnButton()
    {
        using var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile("a.txt", "line one\n");
        repo.Commit("One");
        var first = Head(repo);
        repo.WriteFile("a.txt", "line one\nline two\n");
        repo.Commit("Two");
        repo.WriteFile("a.txt", "line one\nline two\nline three\n");
        repo.Commit("Three");

        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 3);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            var blameHost = browser.FindControl<BlameView>("BlameHost")!;
            var blameControl = blameHost.FindControl<BlameViewControl>("BlameControl")!;
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Blame && model.Blame is { State: BlameState.Ready } &&
                                          blameControl.IsFocused && blameControl.Lines is { Count: 3 });
            var blame = model.Blame!;
            Assert.True(blame.ShowCommitEnabled);

            WindowDriver.Press(browser, PhysicalKey.Home);
            await driver.WaitForAsync(() => blame.CurrentLine == 1 && blame.CurrentCommit?.Sha == first);
            WindowDriver.Press(browser, PhysicalKey.Enter);

            var historyView = browser.FindControl<RepoHistoryView>("HistoryView")!;
            await driver.WaitForAsync(() =>
                model.DetailMode == BrowserDetailMode.History
                && historyView.IsEffectivelyVisible
                && model.History is
                {
                    Entries.Count: 3,
                    SelectedEntries.Count: 1,
                    IsBlamePinned: false,
                    IsLoading: false,
                    DiffLines.Count: > 0,
                } history
                && history.SelectedEntries[0].Sha == first
                && !history.IsDiffOutdated
                && history.DiffHeader.StartsWith("Changes in a.txt (file): ", StringComparison.Ordinal));
            var loaded = model.History!;
            Assert.Equal(first, Assert.Single(loaded.SelectedEntries).Sha);
            Assert.Null(loaded.SelectionNotice);
            Assert.True(loaded.Entries.Count == 3);
            var list = HistoryListOf(browser);
            Assert.Contains(loaded.SelectedEntries[0], list.SelectedItems!.Cast<FileHistoryEntry>());
            var returnButton = ReturnButtonOf(historyView);
            Assert.False(returnButton.IsEffectivelyVisible);
            Assert.Equal(ReturnToolTip, ToolTip.GetTip(returnButton));
        });
    }

    [Fact]
    public async Task PinnedBlameCommit_ShowsReturnAtMinimumSize_ThenRestoresSelectionScrollAndFocus()
    {
        using var repo = new TempRepo();
        var fixture = CreateMergeRepo(repo, mainCommits: 12);

        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: fixture.CommitCount);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History &&
                                          model.History is { IsLoading: false } loading &&
                                          loading.Entries.Count == fixture.PathCount);
            var history = model.History!;
            var historyView = browser.FindControl<RepoHistoryView>("HistoryView")!;
            model.HistoryFirstParent = true;
            await driver.WaitForAsync(() =>
                model.History is { HasReachedEnd: true, IsLoading: false } current
                && current.Entries.Count == fixture.PathCount
                && current.Entries.All(entry => entry.Sha != fixture.SideSha));
            history = model.History!;
            Assert.Same(history, model.History);
            browser.Width = browser.MinWidth;
            browser.Height = browser.MinHeight;
            browser.UpdateLayout();
            await driver.WaitForAsync(() => browser.ClientSize == new Size(browser.MinWidth, browser.MinHeight));
            var list = HistoryListOf(browser);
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
                .Where(item => item.DataContext is FileHistoryEntry && item.Bounds.Height > 0)
                .OrderBy(item => item.TranslatePoint(default, list)?.Y ?? 0)
                .ToList();
            Assert.True(visible.Count >= 3);
            WindowDriver.Click(visible[1]);
            await driver.WaitForAsync(() => history.SelectedEntries.Count == 1);
            ClickWithModifiers(visible[2], WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => history.SelectedEntries.Count == 2 &&
                                          history.DiffHeader.StartsWith("Compare a.txt (file): ", StringComparison.Ordinal));
            var selectedShas = history.SelectedEntries.Select(entry => entry.Sha).ToArray();

            WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            var blameControl = browser.FindControl<BlameView>("BlameHost")!.FindControl<BlameViewControl>("BlameControl")!;
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Blame && model.Blame is { State: BlameState.Ready } &&
                                          blameControl.IsFocused && blameControl.Lines is { Count: 3 });
            var blame = model.Blame!;
            WindowDriver.Press(browser, PhysicalKey.End);
            await driver.WaitForAsync(() => blame.CurrentLine == 3 && blame.CurrentCommit?.Sha == fixture.SideSha);
            var sideCommit = blame.CurrentCommit!;
            WindowDriver.Press(browser, PhysicalKey.Enter);

            await driver.WaitForAsync(() =>
                model.DetailMode == BrowserDetailMode.History
                && historyView.IsEffectivelyVisible
                && history is
                {
                    IsBlamePinned: true,
                    CanReturnToHistory: true,
                    HasReachedEnd: true,
                    IsLoading: false,
                    DiffLines.Count: > 0,
                }
                && history.DiffHeader == $"Changes in a.txt (file): {sideCommit.ShortSha} {sideCommit.Summary}"
                && history.SelectionNotice == $"Commit {sideCommit.ShortSha} from Blame is not listed in this path history.");
            Assert.Equal(fixture.PathCount, history.Entries.Count);
            Assert.All(history.Entries, entry => Assert.NotEqual(fixture.SideSha, entry.Sha));
            Assert.Empty(history.SelectedEntries);
            Assert.Null(history.SelectedEntry);
            Assert.Contains(history.DiffLines!, line => line.Kind == DiffLineKind.Added && line.Text == "three-side");
            Assert.Equal(fixture.MergeSha, model.CommitSha);
            Assert.Equal("refs/heads/main", model.Reference);
            Assert.True(model.HistoryFirstParent);

            var returnButton = ReturnButtonOf(historyView);
            await driver.WaitForAsync(() => returnButton.IsEffectivelyVisible && returnButton.IsEffectivelyEnabled);
            Assert.Equal(ReturnToolTip, ToolTip.GetTip(returnButton));
            var historyBounds = historyView.Bounds;
            var returnPoint = returnButton.TranslatePoint(default, historyView);
            Assert.True(returnPoint.HasValue && returnPoint.Value.X >= -0.5 &&
                        returnPoint.Value.X + returnButton.Bounds.Width <= historyBounds.Width + 0.5,
                $"return button cut: {returnPoint} width {returnButton.Bounds.Width} of {historyBounds.Width}");
            var notice = historyView.GetVisualDescendants().OfType<TextBlock>()
                .Single(block => block.Text == history.SelectionNotice);
            Assert.True(notice.IsEffectivelyVisible);
            Assert.Equal(TextWrapping.Wrap, notice.TextWrapping);
            var noticePoint = notice.TranslatePoint(default, historyView);
            Assert.True(noticePoint.HasValue && noticePoint.Value.X >= -0.5 &&
                        noticePoint.Value.X + notice.Bounds.Width <= historyBounds.Width + 0.5,
                $"notice cut: {noticePoint} width {notice.Bounds.Width} of {historyBounds.Width}");
            var diffPane = historyView.GetVisualDescendants().OfType<DiffPane>().Single();
            Assert.True(list.Bounds.Height > 20, $"list height {list.Bounds.Height}");
            Assert.True(diffPane.Bounds.Height > 20, $"diff height {diffPane.Bounds.Height}");
            Assert.True(diffPane.IsEffectivelyVisible);

            WindowDriver.Click(returnButton);

            await driver.WaitForAsync(() =>
                !history.IsBlamePinned
                && !history.CanReturnToHistory
                && history.SelectionNotice is null
                && !returnButton.IsEffectivelyVisible
                && history.SelectedEntries.Count == 2
                && history.SelectedEntries.Select(entry => entry.Sha).SequenceEqual(selectedShas)
                && history.DiffHeader.StartsWith("Compare a.txt (file): ", StringComparison.Ordinal)
                && history.DiffLines is { Count: > 0 }
                && !history.IsDiffOutdated);
            await driver.WaitForAsync(() => list.IsKeyboardFocusWithin,
                () => $"focused: {browser.FocusManager?.GetFocusedElement()?.GetType().Name ?? "null"}");
            await driver.WaitForAsync(() => history.FirstVisibleEntry?.Invoke() is { } after &&
                                          after.Sha == before.Sha && Math.Abs(after.Offset - before.Offset) <= 2.0);
            Assert.DoesNotContain(history.Entries, entry => entry.Sha == fixture.SideSha);
        });
    }

    [Fact]
    public async Task PinnedCommit_ManualSelectionWinsOverLateLocate()
    {
        using var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("One");
        var first = Head(repo);
        repo.WriteFile("a.txt", "one\ntwo\n");
        repo.Commit("Two");
        var middle = Head(repo);
        repo.WriteFile("a.txt", "one\ntwo\nthree\n");
        repo.Commit("Three");
        var head = Head(repo);

        await app.RunAsync(async driver =>
        {
            var releaseTarget = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async IAsyncEnumerable<FileHistoryCommit> Source(
                PathHistoryQuery query, [EnumeratorCancellation] CancellationToken token)
            {
                await Task.Yield();
                token.ThrowIfCancellationRequested();
                yield return HistoryCommit(head, "Three", "a.txt");
                yield return HistoryCommit(first, "One", "a.txt");
                await releaseTarget.Task.WaitAsync(token);
                yield return HistoryCommit(middle, "Two", "a.txt");
            }

            var browser = await OpenControlledBrowserAsync(driver, repo, historySource: Source);
            try
            {
                var model = browser.Model;
                var historyView = browser.Window.FindControl<RepoHistoryView>("HistoryView")!;
                var list = HistoryListOf(browser.Window);
                await ClickTreeRowAsync(driver, browser.Window, model, "a.txt");
                WindowDriver.Press(browser.Window, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
                await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History &&
                                              model.History is { Entries.Count: 2, IsLoading: true, HasReachedEnd: false });
                var history = model.History!;
                var target = new BlameCommit(
                    middle,
                    "Example Author",
                    "author@example.com",
                    DateTimeOffset.UnixEpoch,
                    "Two",
                    false,
                    null,
                    null,
                    "a.txt");

                await history.ShowBlameCommitAsync(history.CurrentQuery!, target);
                await driver.WaitForAsync(() =>
                    history is
                    {
                        IsBlamePinned: true,
                        CanReturnToHistory: true,
                        SelectionNotice: not null,
                        DiffLines.Count: > 0,
                    }
                    && history.SelectionNotice == $"Locating {target.ShortSha} in this history…");
                var returnButton = ReturnButtonOf(historyView);
                await driver.WaitForAsync(() => returnButton.IsEffectivelyVisible);

                var container = await RowContainerAsync(driver, list, history.Entries[0]);
                WindowDriver.Click(container);
                await driver.WaitForAsync(() =>
                    !history.IsBlamePinned
                    && !history.CanReturnToHistory
                    && history.SelectionNotice is null
                    && !returnButton.IsEffectivelyVisible
                    && history is { SelectedEntries.Count: 1, DiffLines.Count: > 0 }
                    && history.SelectedEntries[0].Sha == head);

                releaseTarget.TrySetResult();
                await driver.WaitForAsync(() =>
                    history is { Entries.Count: 3, IsLoading: false, HasReachedEnd: true }
                    && !history.IsBlamePinned
                    && history.SelectedEntries.Count == 1
                    && history.SelectedEntries[0].Sha == head
                    && history.DiffHeader.StartsWith("Changes in a.txt (file): ", StringComparison.Ordinal)
                    && history.DiffHeader.Contains(history.Entries[0].ShortSha, StringComparison.Ordinal));
                Assert.Null(history.SelectionNotice);
                Assert.False(returnButton.IsEffectivelyVisible);
            }
            finally
            {
                releaseTarget.TrySetResult();
                await browser.CloseAsync(driver);
            }
        });
    }

    [Fact]
    public async Task PinnedCommit_NodeAndRefChangeClearPinWithoutRestore()
    {
        using var repo = new TempRepo();
        var fixture = CreateMergeRepo(repo, mainCommits: 1);

        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: fixture.CommitCount);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History &&
                                          model.History is { IsLoading: false } loading &&
                                          loading.Entries.Count == fixture.PathCount);
            var history = model.History!;
            var historyView = browser.FindControl<RepoHistoryView>("HistoryView")!;
            model.HistoryFirstParent = true;
            await driver.WaitForAsync(() =>
                model.History is { HasReachedEnd: true, IsLoading: false } current
                && current.Entries.Count == fixture.PathCount
                && current.Entries.All(entry => entry.Sha != fixture.SideSha));
            history = model.History!;
            var returnButton = ReturnButtonOf(historyView);
            var blameControl = browser.FindControl<BlameView>("BlameHost")!.FindControl<BlameViewControl>("BlameControl")!;
            var sideCommit = await PinSideCommitAsync(driver, browser, model, blameControl, history, fixture.SideSha);
            await driver.WaitForAsync(() => history is
            {
                IsBlamePinned: true,
                HasReachedEnd: true,
                DiffLines.Count: > 0,
            } && returnButton.IsEffectivelyVisible);
            Assert.Equal($"Changes in a.txt (file): {sideCommit.ShortSha} {sideCommit.Summary}", history.DiffHeader);
            Assert.Equal($"Commit {sideCommit.ShortSha} from Blame is not listed in this path history.", history.SelectionNotice);

            await ClickTreeRowAsync(driver, browser, model, "b.txt");
            await driver.WaitForAsync(() =>
                history.Header == "History: b.txt (file)"
                && history is { HasReachedEnd: true, IsLoading: false, Entries.Count: > 0 }
                && !history.IsBlamePinned
                && !history.CanReturnToHistory
                && history.SelectionNotice is null
                && !returnButton.IsEffectivelyVisible
                && history.DiffHeader.StartsWith("Changes in b.txt (file): ", StringComparison.Ordinal));
            Assert.DoesNotContain(sideCommit.ShortSha, history.DiffHeader, StringComparison.Ordinal);
            Assert.All(history.Entries, entry => Assert.Equal("b.txt", entry.Path));

            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() =>
                history.Header == "History: a.txt (file)"
                && history is { HasReachedEnd: true, IsLoading: false }
                && history.Entries.Count == fixture.PathCount
                && history.SelectedEntries.Count == 1);
            sideCommit = await PinSideCommitAsync(driver, browser, model, blameControl, history, fixture.SideSha);
            await driver.WaitForAsync(() => history.IsBlamePinned && returnButton.IsEffectivelyVisible);

            await SelectRefTextAsync(driver, browser, model, "refs/heads/side");
            await driver.WaitForAsync(() =>
                model.Reference == "refs/heads/side"
                && model.CommitSha == fixture.SideSha
                && history is { HasReachedEnd: true, IsLoading: false, Entries.Count: 2 }
                && history.Entries.Any(entry => entry.Sha == fixture.SideSha)
                && !history.IsBlamePinned
                && !history.CanReturnToHistory
                && history.SelectionNotice is null
                && !returnButton.IsEffectivelyVisible
                && history.DiffHeader.StartsWith("Changes in a.txt (file): ", StringComparison.Ordinal));
            Assert.Equal([fixture.SideSha], history.SelectedEntries.Select(entry => entry.Sha));
            Assert.Contains(history.Entries, entry => entry.Sha == fixture.SideSha);
            var selected = history.SelectedEntries.Select(entry => entry.Sha).ToArray();
            await history.ReturnToHistoryAsync();
            Assert.Equal(selected, history.SelectedEntries.Select(entry => entry.Sha));
            Assert.False(history.IsBlamePinned);
        });
    }

    [Fact]
    public async Task PinnedCommit_ReturnWithSlowDiff_DoesNotStealFocusFromTree()
    {
        using var repo = new TempRepo();
        var fixture = CreateMergeRepo(repo, mainCommits: 1);

        await app.RunAsync(async driver =>
        {
            var diff = new HistoryDiffGate();
            var browser = await OpenControlledBrowserAsync(
                driver,
                repo,
                commitDiff: diff.Commit,
                comparisonDiff: diff.Compare);
            HistoryDiffGate.HeldCall? held = null;
            try
            {
                var model = browser.Model;
                var historyView = browser.Window.FindControl<RepoHistoryView>("HistoryView")!;
                var tree = browser.Window.FindControl<ListBox>("TreeList")!;
                await ClickTreeRowAsync(driver, browser.Window, model, "a.txt");
                model.HistoryFirstParent = true;
                WindowDriver.Press(browser.Window, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
                await driver.WaitForAsync(() =>
                    model.DetailMode == BrowserDetailMode.History
                    && model.History is
                    {
                        HasReachedEnd: true,
                        IsLoading: false,
                        SelectedEntries.Count: 1,
                        DiffLines.Count: > 0,
                    } loaded
                    && loaded.Entries.Count == 3
                    && loaded.Entries.All(entry => entry.Sha != fixture.SideSha)
                    && !loaded.IsDiffOutdated);
                var history = model.History!;
                await history.SetSelectionAsync([history.Entries[1]]);
                await driver.WaitForAsync(() =>
                    history is { SelectedEntries.Count: 1, DiffLines.Count: > 0 }
                    && history.SelectedEntries[0].Sha == history.Entries[1].Sha
                    && !history.IsDiffOutdated);
                var previousSha = history.SelectedEntries[0].Sha;
                var blameControl = browser.Window.FindControl<BlameView>("BlameHost")!
                    .FindControl<BlameViewControl>("BlameControl")!;
                await PinSideCommitAsync(driver, browser.Window, model, blameControl, history, fixture.SideSha);
                await driver.WaitForAsync(() =>
                    history is
                    {
                        IsBlamePinned: true,
                        HasReachedEnd: true,
                        IsLoading: false,
                        DiffLines.Count: > 0,
                    }
                    && !history.IsDiffOutdated
                    && history.SelectionNotice is not null);
                var returnButton = ReturnButtonOf(historyView);
                await driver.WaitForAsync(() => returnButton.IsEffectivelyVisible);

                held = diff.HoldNext();
                WindowDriver.Click(returnButton);
                await held.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.False(history.IsBlamePinned);
                Assert.Null(history.SelectionNotice);
                Assert.Equal(previousSha, Assert.Single(history.SelectedEntries).Sha);
                Assert.False(returnButton.IsEffectivelyVisible);

                var treeRow = model.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "a.txt");
                tree.ScrollIntoView(treeRow);
                tree.UpdateLayout();
                var treeItem = Assert.IsType<ListBoxItem>(tree.ContainerFromItem(treeRow));
                WindowDriver.Click(treeItem);
                await driver.WaitForAsync(() => tree.IsKeyboardFocusWithin);
                Assert.False(IsFocusInside(historyView, browser.Window));

                held.Release("returned-focus");
                await driver.WaitForAsync(() =>
                    history is { DiffLines.Count: > 0 }
                    && !history.IsDiffOutdated
                    && history.DiffLines.Any(line => line.Text.Contains("returned-focus", StringComparison.Ordinal)));
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

                Assert.True(
                    tree.IsKeyboardFocusWithin,
                    $"focused: {browser.Window.FocusManager?.GetFocusedElement()?.GetType().Name ?? "null"}");
                Assert.False(IsFocusInside(historyView, browser.Window));
                Assert.Equal(previousSha, Assert.Single(history.SelectedEntries).Sha);
                Assert.False(history.IsBlamePinned);
            }
            finally
            {
                held?.Release("returned-focus");
                await browser.CloseAsync(driver);
            }
        });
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

    private static async Task<BlameCommit> PinSideCommitAsync(
        WindowDriver driver,
        RepoBrowserWindow browser,
        RepoBrowserViewModel model,
        BlameViewControl blameControl,
        FileHistoryViewModel history,
        string sideSha)
    {
        WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
        await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Blame && model.Blame is { State: BlameState.Ready } &&
                                      blameControl.IsFocused && blameControl.Lines is { Count: 3 });
        var blame = model.Blame!;
        WindowDriver.Press(browser, PhysicalKey.End);
        await driver.WaitForAsync(() => blame.CurrentLine == 3 && blame.CurrentCommit?.Sha == sideSha);
        var commit = blame.CurrentCommit!;
        WindowDriver.Press(browser, PhysicalKey.Enter);
        await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History && history.IsBlamePinned);
        return commit;
    }

    private static string Head(TempRepo repo) => repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

    private static MergeFixture CreateMergeRepo(TempRepo repo, int mainCommits)
    {
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile("a.txt", "one\ntwo\nthree\n");
        repo.WriteFile("b.txt", "b\n");
        repo.Commit("Base");
        var baseSha = Head(repo);
        repo.Branch("side");
        for (var i = 1; i <= mainCommits; i++)
        {
            repo.WriteFile("a.txt", $"one-main-{i}\ntwo\nthree\n");
            repo.Commit($"Main {i}");
        }

        repo.Checkout("side");
        repo.WriteFile("a.txt", "one\ntwo\nthree-side\n");
        repo.Commit("Side");
        var sideSha = Head(repo);
        repo.Checkout("main");
        repo.Run("merge", "--no-ff", "side", "-m", "Merge side");
        var mergeSha = Head(repo);
        Assert.Contains("three-side", File.ReadAllText(Path.Combine(repo.RepoPath, "a.txt")));
        return new MergeFixture(baseSha, sideSha, mergeSha, mainCommits + 3, mainCommits + 2);
    }

    private static FileHistoryCommit HistoryCommit(string sha, string subject, string path) =>
        new(new Commit(sha, [], "Example Author", "author@example.com", DateTimeOffset.UnixEpoch, subject), path);

    private static ListBox HistoryListOf(RepoBrowserWindow browser) =>
        browser.FindControl<RepoHistoryView>("HistoryView")!.FindControl<ListBox>("HistoryList")!;

    private static Button ReturnButtonOf(RepoHistoryView historyView) =>
        historyView.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, "Return to history"));

    private static async Task<ListBoxItem> RowContainerAsync(WindowDriver driver, ListBox list, object item)
    {
        list.ScrollIntoView(item);
        list.UpdateLayout();
        await driver.WaitForAsync(() => list.ContainerFromItem(item) is ListBoxItem);
        return Assert.IsType<ListBoxItem>(list.ContainerFromItem(item));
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

    private static async Task SelectRefTextAsync(
        WindowDriver driver, RepoBrowserWindow browser, RepoBrowserViewModel model, string text)
    {
        var button = browser.FindControl<Button>("RefPickerButton")!;
        WindowDriver.Click(button);
        var input = browser.FindControl<TextBox>("RefInput")!;
        await driver.WaitForAsync(() => input.IsFocused);
        input.Text = text;
        WindowDriver.Press(browser, PhysicalKey.Enter);
        await driver.WaitForAsync(() => model.Reference == text && button.Flyout?.IsOpen == false);
    }

    private static async Task<ControlledBrowser> OpenControlledBrowserAsync(
        WindowDriver driver,
        TempRepo repo,
        Func<PathHistoryQuery, CancellationToken, IAsyncEnumerable<FileHistoryCommit>>? historySource = null,
        Func<string, string?, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? commitDiff = null,
        Func<string, string, string?, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? comparisonDiff = null)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var ops = new RepoTreeOps(repo.Runner);
        var host = new ControlledHost();
        var observed = new List<Task>();
        var dispatcher = new AvaloniaUiDispatcher();
        var syntax = new SyntaxService(dispatcher, HighlightFixture.CreateLoader(_ => { }), _ => { });
        var dependencies = new RepoBrowserDependencies(dispatcher, syntax, new DiffDisplayViewModel());
        var model = new RepoBrowserViewModel(
            session,
            new RepoTreeCache(),
            host,
            "harbor",
            BrowserReference.Named("refs/heads/main"),
            _ => true,
            (value, token) => ops.ResolveCommitAsync(session.RepoPath, value, token),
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

    private sealed record MergeFixture(string BaseSha, string SideSha, string MergeSha, int CommitCount, int PathCount);

    private sealed class ControlledHost : IRepoBrowserHost
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public bool HasSubscribers => RefsChanged is not null || Closed is not null;
    }

    private sealed class ControlledBrowser(
        RepoBrowserWindow window,
        RepoBrowserViewModel model,
        ControlledHost host,
        List<Task> observed)
    {
        public RepoBrowserWindow Window { get; } = window;

        public RepoBrowserViewModel Model { get; } = model;

        public async Task CloseAsync(WindowDriver driver)
        {
            if (Window.IsVisible)
            {
                Window.Close();
                await driver.ConfirmCloseAsync(Window);
            }

            await driver.WaitForAsync(() => !Window.IsVisible && !host.HasSubscribers);
            Task[] pending;
            lock (observed)
            {
                pending = [.. observed];
            }

            await Task.WhenAll(pending);
        }
    }
}
