using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;

namespace Woodpile.Tests.App;

public sealed class FileHistorySelectionTests
{
    private static readonly PathHistoryQuery Query = new("HEAD", "a.txt", IsFolder: false);

    [Fact]
    public async Task SetSelection_QueryHeaders_ZeroOneTwoThree_AndNoDiffForZeroOrThree()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        var commits = MakeCommits(4);
        script.EmitRange(commits);
        script.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([]);

        Assert.Equal("Select a commit to view changes.", history.DiffHeader);
        Assert.Null(history.DiffLines);
        Assert.Empty(diff.Calls);
        Assert.Equal(string.Empty, history.SelectionSummary);
        Assert.True(history.CanSelectFirst);

        await history.SetSelectionAsync([history.Entries[0]]);
        Assert.Equal($"Changes in a.txt (file): {history.Entries[0].ShortSha} {history.Entries[0].Subject}", history.DiffHeader);
        Assert.Equal([history.Entries[0].Sha], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.Same(history.Entries[0], history.SelectedEntry);
        Assert.Single(diff.Calls);

        await history.SetSelectionAsync([history.Entries[0], history.Entries[2]]);
        Assert.Equal(
            $"Compare a.txt (file): {history.Entries[2].ShortSha} → {history.Entries[0].ShortSha}",
            history.DiffHeader);
        Assert.Equal(
            $"2 selected: {history.Entries[2].ShortSha} → {history.Entries[0].ShortSha}",
            history.SelectionSummary);
        Assert.Equal(2, diff.Calls.Count);
        var comparison = diff.Calls[^1];
        Assert.True(comparison.IsComparison);
        Assert.Equal(history.Entries[2].Sha, comparison.From);
        Assert.Equal(history.Entries[0].Sha, comparison.To);

        var callsBefore = diff.Calls.Count;
        await history.SetSelectionAsync([history.Entries[0], history.Entries[1], history.Entries[2]]);
        Assert.Equal("Select one commit for diff or two to compare.", history.DiffHeader);
        Assert.Null(history.DiffLines);
        Assert.Equal(3, history.SelectedEntries.Count);
        Assert.Equal(string.Empty, history.SelectionSummary);
        Assert.Equal(callsBefore, diff.Calls.Count);

        await history.SelectFirstAsync();
        Assert.Equal([history.Entries[0].Sha], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.Equal($"Changes in a.txt (file): {history.Entries[0].ShortSha} {history.Entries[0].Subject}", history.DiffHeader);
    }

    [Fact]
    public async Task SetSelection_RootAndFolderNodeHeaders()
    {
        var ui = new InlineUiDispatcher();
        var source = new ScriptedSource();
        var diff = new FakeDiff();
        var rootQuery = new PathHistoryQuery("main", string.Empty, IsFolder: true);
        using (var history = Create(ui, source, diff))
        {
            var script = source.AddScript(rootQuery);
            script.EmitRange(MakeCommits(2));
            script.Complete();
            await history.OpenAsync(rootQuery);
            await history.SetSelectionAsync([]);
            await history.SetSelectionAsync([history.Entries[0]]);
            Assert.StartsWith("Changes in repository root: ", history.DiffHeader);
        }

        var folderQuery = new PathHistoryQuery("main", "src", IsFolder: true);
        source = new ScriptedSource();
        using (var history = Create(ui, source, diff))
        {
            var script = source.AddScript(folderQuery);
            script.EmitRange(MakeCommits(2));
            script.Complete();
            await history.OpenAsync(folderQuery);
            await history.SetSelectionAsync([]);
            await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);
            Assert.StartsWith("Compare src (folder): ", history.DiffHeader);
        }
    }

    [Fact]
    public async Task ControlCharactersInPath_AreEscapedInHeadersOnly()
    {
        var ui = new InlineUiDispatcher();
        var source = new ScriptedSource();
        var diff = new FakeDiff();
        var path = "dir/a\nb.txt";
        var query = new PathHistoryQuery("HEAD", path, IsFolder: false);
        using var history = Create(ui, source, diff);
        var script = source.AddScript(query);
        script.EmitRange(MakeCommits(2, path));
        script.Complete();

        await history.OpenAsync(query);
        await history.SetSelectionAsync([history.Entries[0]]);

        Assert.Equal("History: dir/a\\nb.txt (file)", history.Header);
        Assert.Equal(
            $"Changes in dir/a\\nb.txt (file): {history.Entries[0].ShortSha} {history.Entries[0].Subject}",
            history.DiffHeader);
        Assert.Equal(path, history.Entries[0].Path);
        Assert.Equal(path, diff.Calls[^1].Path);
        Assert.Equal(query, source.Queries[^1]);
    }

    [Fact]
    public async Task ComparisonOrder_ComesFromLogIndex_NotClickOrderOrAuthorDate()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var commits = MakeCommits(3);
        commits[0] = new FileHistoryCommit(
            new Commit("a" + new string('0', 39), [], "Old author", "a@example.com", new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero), "Newest"),
            "a.txt");
        commits[1] = new FileHistoryCommit(
            new Commit("b" + new string('0', 39), [], "Middle", "b@example.com", new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), "Middle"),
            "a.txt");
        commits[2] = new FileHistoryCommit(
            new Commit("c" + new string('0', 39), [], "New author", "c@example.com", new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero), "Oldest"),
            "a.txt");
        var script = source.AddScript(Query);
        script.EmitRange(commits);
        script.Complete();
        await history.OpenAsync(Query);

        await history.SetSelectionAsync([history.Entries[2], history.Entries[0]]);
        var first = history.SelectedEntries.Select(entry => entry.Sha).ToArray();
        var firstCall = diff.Calls[^1];
        Assert.Equal([commits[0].Commit.Sha, commits[2].Commit.Sha], first);
        Assert.Equal(commits[2].Commit.Sha, firstCall.From);
        Assert.Equal(commits[0].Commit.Sha, firstCall.To);

        await history.SetSelectionAsync([history.Entries[0], history.Entries[2]]);
        Assert.Equal(first, history.SelectedEntries.Select(entry => entry.Sha).ToArray());
        var secondCall = diff.Calls[^1];
        Assert.Equal(commits[2].Commit.Sha, secondCall.From);
        Assert.Equal(commits[0].Commit.Sha, secondCall.To);
    }

    [Fact]
    public async Task SetSelection_NormalizesExactShaDuplicatesCurrentObjectsAndStaleEntries()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var sha40 = new string('a', 40);
        var sha64 = new string('a', 63) + "b";
        var upper = new string('C', 40);
        var commits = new[]
        {
            WithSha(0, sha40),
            WithSha(1, sha64),
            WithSha(2, upper),
        };
        var script = source.AddScript(Query);
        script.EmitRange(commits);
        script.Complete();
        await history.OpenAsync(Query);

        await history.SetSelectionAsync(
        [
            new FileHistoryEntry(sha40, sha40[..7], "stale", "x", "x", DateTimeOffset.UnixEpoch, "a.txt"),
            new FileHistoryEntry(sha40, sha40[..7], "duplicate", "x", "x", DateTimeOffset.UnixEpoch, "a.txt"),
            new FileHistoryEntry(sha40[..7], sha40[..7], "short", "x", "x", DateTimeOffset.UnixEpoch, "a.txt"),
            new FileHistoryEntry(sha40.ToUpperInvariant(), "A", "wrong case", "x", "x", DateTimeOffset.UnixEpoch, "a.txt"),
            new FileHistoryEntry("missing", "missing", "missing", "x", "x", DateTimeOffset.UnixEpoch, "a.txt"),
        ]);

        Assert.Equal([sha40], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.Same(history.Entries[0], Assert.Single(history.SelectedEntries));

        await history.SetSelectionAsync([history.Entries[1], history.Entries[2]]);
        Assert.Equal([sha64, upper], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.All(history.SelectedEntries, entry => Assert.Contains(entry, history.Entries));

        await history.SetSelectionAsync([new FileHistoryEntry(upper.ToLowerInvariant(), "c", "wrong case", "x", "x", DateTimeOffset.UnixEpoch, "a.txt")]);
        Assert.Empty(history.SelectedEntries);
    }

    [Fact]
    public async Task AutoSelect_OnlyOnceOnNewContext_AndNotOnRefreshWithEmptySelection()
    {
        var (history, _, source, _) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange(MakeCommits(200));
        script.Complete();
        await history.OpenAsync(Query);
        Assert.Single(history.SelectedEntries);
        Assert.Same(history.Entries[0], history.SelectedEntries[0]);

        await history.SetSelectionAsync([]);
        Assert.Empty(history.SelectedEntries);
        Assert.True(history.CanSelectFirst);

        var next = source.AddScript(Query);
        next.EmitRange(MakeCommits(2, "a.txt", 1000));
        next.Complete();
        await history.RefreshAsync();
        Assert.Empty(history.SelectedEntries);
        Assert.Null(history.SelectionNotice);
        Assert.Equal(2, history.Entries.Count);
        Assert.True(history.CanSelectFirst);
    }

    [Fact]
    public async Task Restore_WaitsForAllSavedShasAcrossBatches_ThenAppliesComparison()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var firstScript = source.AddScript(Query);
        var initial = MakeCommits(3);
        firstScript.EmitRange(initial);
        firstScript.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0], history.Entries[2]]);
        var callsBeforeRefresh = diff.Calls.Count;

        var secondScript = source.AddScript(Query);
        var batch1 = new List<FileHistoryCommit>();
        batch1.AddRange(MakeCommits(199, "a.txt", 10));
        batch1.Add(WithSha(999, initial[0].Commit.Sha, "a.txt"));
        secondScript.EmitRange(batch1);
        var refresh = history.RefreshAsync();
        await WaitForSummaryAsync(history, "200 commits…");

        Assert.Equal(callsBeforeRefresh, diff.Calls.Count);
        Assert.Empty(history.SelectedEntries);
        Assert.False(history.CanSelectFirst);
        Assert.Null(history.SelectionNotice);

        secondScript.Emit(WithSha(1000, initial[2].Commit.Sha, "a.txt"));
        secondScript.Complete();
        await refresh;

        Assert.Equal(201, history.Entries.Count);
        Assert.Equal([initial[0].Commit.Sha, initial[2].Commit.Sha], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.Equal(callsBeforeRefresh + 1, diff.Calls.Count);
        var call = diff.Calls[^1];
        Assert.True(call.IsComparison);
        Assert.Equal(initial[2].Commit.Sha, call.From);
        Assert.Equal(initial[0].Commit.Sha, call.To);
        Assert.Null(history.SelectionNotice);
        Assert.StartsWith($"Compare a.txt (file): {history.SelectedEntries[1].ShortSha} → {history.SelectedEntries[0].ShortSha}", history.DiffHeader);
    }

    [Fact]
    public async Task Restore_EofMissingShas_SetsNoticeAndNoFallback()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var initial = MakeCommits(3);
        var first = source.AddScript(Query);
        first.EmitRange(initial);
        first.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);

        var partial = source.AddScript(Query);
        partial.EmitRange([initial[0], WithSha(50, "f" + new string('0', 39), "a.txt")]);
        partial.Complete();
        await history.RefreshAsync();
        Assert.Equal("Some selected commits are no longer in this history.", history.SelectionNotice);
        Assert.Equal([initial[0].Commit.Sha], history.SelectedEntries.Select(entry => entry.Sha));

        var (secondHistory, secondUi, secondSource, secondDiff) = Create();
        using var __ = secondHistory;
        var secondInitial = MakeCommits(2);
        var secondFirst = secondSource.AddScript(Query);
        secondFirst.EmitRange(secondInitial);
        secondFirst.Complete();
        await secondHistory.OpenAsync(Query);
        await secondHistory.SetSelectionAsync([secondHistory.Entries[0], secondHistory.Entries[1]]);
        var none = secondSource.AddScript(Query);
        none.EmitRange([WithSha(60, "e" + new string('0', 39), "a.txt"), WithSha(61, "d" + new string('0', 39), "a.txt")]);
        none.Complete();
        await secondHistory.RefreshAsync();

        Assert.Equal("Selected commits are no longer in this history.", secondHistory.SelectionNotice);
        Assert.Empty(secondHistory.SelectedEntries);
        Assert.Equal("Select a commit to view changes.", secondHistory.DiffHeader);
        Assert.Null(secondHistory.DiffLines);
        Assert.True(secondHistory.CanSelectFirst);
        Assert.Equal("2 commits", secondHistory.Summary);
    }

    [Fact]
    public async Task Restore_OneFound_ShowsSingleDiff_AndNoSavedFoundIsEmpty()
    {
        var (history, _, source, diff) = Create();
        using var _ = history;
        var initial = MakeCommits(2);
        var first = source.AddScript(Query);
        first.EmitRange(initial);
        first.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);

        var onlyOne = source.AddScript(Query);
        onlyOne.EmitRange([WithSha(10, initial[0].Commit.Sha, "a.txt"), WithSha(11, "d" + new string('0', 39), "a.txt")]);
        onlyOne.Complete();
        await history.RefreshAsync();

        Assert.Equal("Some selected commits are no longer in this history.", history.SelectionNotice);
        var selected = Assert.Single(history.SelectedEntries);
        Assert.Equal(initial[0].Commit.Sha, selected.Sha);
        Assert.StartsWith("Changes in a.txt (file): ", history.DiffHeader);
        Assert.Equal(initial[0].Commit.Sha, diff.Calls[^1].From);
    }

    [Fact]
    public async Task Restore_ErrorBeforeEof_KeepsPendingForRetry()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var initial = MakeCommits(2);
        var first = source.AddScript(Query);
        first.EmitRange(initial);
        first.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);

        var failing = source.AddScript(Query);
        failing.Emit(initial[0]);
        failing.Fail(new InvalidOperationException("broken"));
        await history.RefreshAsync();

        Assert.Equal("History is incomplete. Retry.", history.SelectionNotice);
        Assert.True(history.CanRetry);
        Assert.False(history.HasReachedEnd);
        Assert.Single(history.Entries);
        Assert.Equal([initial[0].Commit.Sha, initial[1].Commit.Sha], history.PendingRestoreShas);
        Assert.False(history.CanSelectFirst);

        var retry = source.AddScript(Query);
        retry.EmitRange(initial);
        retry.Complete();
        await history.RetryAsync();

        Assert.Null(history.SelectionNotice);
        Assert.False(history.CanRetry);
        Assert.True(history.HasReachedEnd);
        Assert.Equal([initial[0].Commit.Sha, initial[1].Commit.Sha], history.SelectedEntries.Select(entry => entry.Sha));
    }

    [Fact]
    public async Task ManualSelectionDuringRestore_CancelsPendingRestore()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var initial = MakeCommits(2);
        var first = source.AddScript(Query);
        first.EmitRange(initial);
        first.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);

        var second = source.AddScript(Query);
        var batch = MakeCommits(199, "a.txt", 20).Append(initial[0]).ToArray();
        second.EmitRange(batch);
        var refresh = history.RefreshAsync();
        await WaitForSummaryAsync(history, "200 commits…");

        await history.SetSelectionAsync([history.Entries[0]]);
        Assert.Equal([history.Entries[0].Sha], history.SelectedEntries.Select(entry => entry.Sha));
        second.Emit(initial[1]);
        second.Complete();
        await refresh;

        Assert.Equal([history.Entries[0].Sha], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.Null(history.SelectionNotice);
        Assert.Empty(history.PendingRestoreShas);
    }

    [Fact]
    public async Task ScrollRestore_ExactNearestAndCancelledByUserScroll()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var initial = MakeCommits(2);
        var first = source.AddScript(Query);
        first.EmitRange(initial);
        first.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0]]);

        var events = new List<FileHistoryScrollRestore>();
        history.ScrollRestoreRequested += (_, e) => events.Add(e);
        history.FirstVisibleEntry = () => new FileHistoryPlace(initial[0].Commit.Sha, 12.5, 0);

        var second = source.AddScript(Query);
        second.EmitRange([WithSha(30, "f" + new string('0', 39), "a.txt"), initial[0], WithSha(31, "e" + new string('0', 39), "a.txt")]);
        second.Complete();
        await history.RefreshAsync();

        var exact = Assert.Single(events);
        Assert.False(exact.IsNearest);
        Assert.Equal(initial[0].Commit.Sha, exact.Target.Sha);
        Assert.Equal(12.5, exact.Target.Offset);
        Assert.Equal(1, exact.Target.Index);

        events.Clear();
        history.FirstVisibleEntry = () => new FileHistoryPlace("missing", 3.5, 5);
        var third = source.AddScript(Query);
        third.EmitRange(MakeCommits(3));
        third.Complete();
        await history.RefreshAsync();

        var nearest = Assert.Single(events);
        Assert.True(nearest.IsNearest);
        Assert.Equal(history.Entries[2].Sha, nearest.Target.Sha);
        Assert.Equal(3.5, nearest.Target.Offset);
        Assert.Equal(2, nearest.Target.Index);

        events.Clear();
        history.FirstVisibleEntry = () => new FileHistoryPlace(initial[0].Commit.Sha, 1, 0);
        var fourth = source.AddScript(Query);
        var fourthRefresh = history.RefreshAsync();
        history.NotifyUserScrolled();
        fourth.EmitRange(initial);
        fourth.Complete();
        await fourthRefresh;
        Assert.Empty(events);
        Assert.Equal([initial[0].Commit.Sha], history.SelectedEntries.Select(entry => entry.Sha));
    }

    [Fact]
    public async Task Suspend_PreservesState_AndRefreshStartsCleanRestoredStream()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var initial = MakeCommits(3);
        var first = source.AddScript(Query);
        first.EmitRange(initial);
        first.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0], history.Entries[2]]);

        history.Suspend();
        Assert.Equal(3, history.Entries.Count);
        Assert.Equal(2, history.SelectedEntries.Count);
        Assert.False(history.IsLoading);
        Assert.True(history.HasReachedEnd);
        Assert.Single(source.Queries);

        var second = source.AddScript(Query);
        var refresh = history.RefreshAsync();
        second.EmitRange(initial);
        second.Complete();
        await refresh;

        Assert.Equal(3, history.Entries.Count);
        Assert.Equal([initial[0].Commit.Sha, initial[2].Commit.Sha], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.Equal(2, source.Queries.Count);
        Assert.True(history.HasReachedEnd);
    }

    [Fact]
    public async Task Suspend_DuringLoad_IgnoresLateDataAndError()
    {
        var (history, _, source, _) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange(MakeCommits(200));
        var open = history.OpenAsync(Query);
        await WaitForSummaryAsync(history, "200 commits…");

        history.Suspend();
        script.Fail(new InvalidOperationException("late"));
        await open;

        Assert.Equal(200, history.Entries.Count);
        Assert.False(history.IsLoading);
        Assert.False(history.HasReachedEnd);
        Assert.False(history.CanRetry);
        Assert.Null(history.SelectionNotice);
    }

    [Fact]
    public async Task StaleDiff_KeepsOldHeaderAndLines_UntilNewDiffOrDeadline()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var commits = MakeCommits(3);
        var script = source.AddScript(Query);
        script.EmitRange(commits);
        script.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0]]);
        var oldLines = history.DiffLines;
        var oldHeader = history.DiffHeader;
        Assert.NotNull(oldLines);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IReadOnlyList<DiffFile>>(TaskCreationOptions.RunContinuationsAsynchronously);
        diff.Handler = (_, token) =>
        {
            started.TrySetResult();
            return release.Task.WaitAsync(token);
        };
        var change = history.SetSelectionAsync([history.Entries[1]]);
        await started.Task;

        Assert.Same(oldLines, history.DiffLines);
        Assert.Equal(oldHeader, history.DiffHeader);
        Assert.True(history.IsDiffOutdated);

        release.SetResult(DefaultDiff("new"));
        await change;
        Assert.False(history.IsDiffOutdated);
        Assert.Equal($"Changes in a.txt (file): {history.Entries[1].ShortSha} {history.Entries[1].Subject}", history.DiffHeader);
        Assert.NotSame(oldLines, history.DiffLines);

        var oldLines2 = history.DiffLines;
        var started2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource<IReadOnlyList<DiffFile>>();
        diff.Handler = (_, token) =>
        {
            started2.TrySetResult();
            return never.Task.WaitAsync(token);
        };
        var secondChange = history.SetSelectionAsync([history.Entries[2]]);
        await started2.Task;
        Assert.Same(oldLines2, history.DiffLines);
        var timer = ui.Timers.Last(timer => timer.Interval == SyntaxService.MaxWait && timer.IsEnabled);
        timer.Tick();
        Assert.Null(history.DiffLines);
        Assert.Null(history.DiffHiddenNotice);
        history.Close();
        await secondChange.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ThreeSelectionAndContextChange_ClearDiffImmediately_WithoutRequest()
    {
        var (history, _, source, diff) = Create();
        using var _ = history;
        var commits = MakeCommits(3);
        var script = source.AddScript(Query);
        script.EmitRange(commits);
        script.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0]]);
        var calls = diff.Calls.Count;

        await history.SetSelectionAsync([history.Entries[0], history.Entries[1], history.Entries[2]]);
        Assert.Null(history.DiffLines);
        Assert.False(history.IsDiffOutdated);
        Assert.Equal(calls, diff.Calls.Count);
        Assert.Equal("Select one commit for diff or two to compare.", history.DiffHeader);

        await history.SetSelectionAsync([history.Entries[0]]);
        var callsWithDiff = diff.Calls.Count;
        Assert.NotNull(history.DiffLines);
        var otherQuery = new PathHistoryQuery("HEAD", "b.txt", IsFolder: false);
        var next = source.AddScript(otherQuery);
        var open = history.OpenAsync(otherQuery);
        Assert.Null(history.DiffLines);
        Assert.Equal("Select a commit to view changes.", history.DiffHeader);
        next.EmitRange(MakeCommits(1, "b.txt"));
        next.Complete();
        await open;
        Assert.Equal(callsWithDiff, diff.Calls.Count);
    }

    [Fact]
    public async Task AutoSelect_ReentrantOverlaySelection_LoadsDiffWithoutCancellingIt()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var commits = MakeCommits(2);
        var script = source.AddScript(Query);
        script.EmitRange(commits);
        script.Complete();
        Task? overlayTask = null;
        history.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FileHistoryViewModel.SelectedEntry) && history.SelectedEntry is { } entry)
            {
                var selected = history.SelectedEntries.Count > 0 ? history.SelectedEntries : new[] { entry };
                overlayTask = history.ShowSelectionAsync(selected);
            }
        };

        await history.OpenAsync(Query);
        Assert.NotNull(overlayTask);
        await overlayTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        var selected = Assert.Single(history.SelectedEntries);
        Assert.Same(history.Entries[0], selected);
        Assert.Same(selected, history.SelectedEntry);
        Assert.Equal($"Changes in a.txt (file): {selected.ShortSha} {selected.Subject}", history.DiffHeader);
        Assert.NotNull(history.DiffLines);
        Assert.Single(diff.Calls);
        Assert.Equal(0, history.CaptureRestoreState().SelectionIntentVersion);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_WithOlderSnapshot_KeepsNewerManualSelection(bool clear)
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var commits = MakeCommits(3);
        var first = source.AddScript(Query);
        first.EmitRange(commits);
        first.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0], history.Entries[2]]);
        var snapshot = history.CaptureRestoreState();
        if (clear)
        {
            await history.SetSelectionAsync([]);
        }
        else
        {
            await history.SetSelectionAsync([history.Entries[1]]);
        }

        var next = source.AddScript(Query);
        next.EmitRange(commits);
        next.Complete();
        await history.RefreshAsync(Query, snapshot);

        if (clear)
        {
            Assert.Empty(history.SelectedEntries);
            Assert.Null(history.SelectedEntry);
            Assert.Null(history.SelectionNotice);
            Assert.True(history.CanSelectFirst);
        }
        else
        {
            Assert.Equal([commits[1].Commit.Sha], history.SelectedEntries.Select(entry => entry.Sha));
            Assert.Null(history.SelectionNotice);
            Assert.False(history.CanSelectFirst);
        }
    }

    [Fact]
    public async Task WhitespaceChange_WhileSuspended_InvalidatesDiff_AndResumeReloadsOnlyDiff()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var commits = MakeCommits(2);
        var script = source.AddScript(Query);
        script.EmitRange(commits);
        script.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0]]);
        Assert.NotNull(history.DiffLines);
        var diffCalls = diff.Calls.Count;
        var sourceCalls = source.Calls;

        history.Suspend();
        history.Whitespace = DiffWhitespace.IgnoreAll;

        Assert.True(history.IsSuspended);
        Assert.Null(history.DiffLines);
        Assert.Equal(diffCalls, diff.Calls.Count);

        await history.ResumeAsync();

        Assert.False(history.IsSuspended);
        Assert.Equal(diffCalls + 1, diff.Calls.Count);
        Assert.Equal(DiffWhitespace.IgnoreAll, diff.Calls[^1].Whitespace);
        Assert.NotNull(history.DiffLines);
        Assert.Equal(sourceCalls, source.Calls);
        Assert.Equal(2, history.Entries.Count);
        Assert.Equal([commits[0].Commit.Sha], history.SelectedEntries.Select(entry => entry.Sha));
    }

    [Fact]
    public async Task WhitespaceChange_ReloadsOnlyDiffForOneOrTwoSelections()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange(MakeCommits(3));
        script.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0]]);
        Assert.Single(diff.Calls);

        history.Whitespace = DiffWhitespace.IgnoreAll;
        await ui.WaitForObservedAsync();
        Assert.Equal(2, diff.Calls.Count);
        Assert.Equal(DiffWhitespace.IgnoreAll, diff.Calls[^1].Whitespace);
        Assert.Equal([history.Entries[0].Sha], history.SelectedEntries.Select(entry => entry.Sha));

        await history.SetSelectionAsync([history.Entries[0], history.Entries[1], history.Entries[2]]);
        var calls = diff.Calls.Count;
        history.Whitespace = DiffWhitespace.Exact;
        await ui.WaitForObservedAsync();
        Assert.Equal(calls, diff.Calls.Count);
    }

    [Fact]
    public async Task LegacyFormatters_PreserveOldStrings()
    {
        var (history, _, source, _) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange(MakeCommits(4));
        script.Complete();
        await history.OpenAsync("a.txt");
        await history.SetSelectionAsync([]);
        Assert.Equal("Select a commit", history.DiffHeader);

        await history.SetSelectionAsync([history.Entries[0]]);
        Assert.Equal($"{history.Entries[0].ShortSha}  {history.Entries[0].Subject}", history.DiffHeader);

        await history.SetSelectionAsync([history.Entries[0], history.Entries[2]]);
        Assert.Equal($"{history.Entries[2].ShortSha} to {history.Entries[0].ShortSha}", history.DiffHeader);

        await history.SetSelectionAsync([history.Entries[0], history.Entries[1], history.Entries[2]]);
        Assert.Equal("Select one commit for diff or two commits to compare", history.DiffHeader);
        history.Close();
        Assert.Equal("Select a commit", history.DiffHeader);
    }

    [Fact]
    public async Task CloseAndDispose_ClearSelectionPendingDiffAndNotice()
    {
        var (history, _, source, _) = Create();
        var commits = MakeCommits(2);
        var script = source.AddScript(Query);
        script.EmitRange(commits);
        script.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);
        history.Close();
        Assert.Empty(history.Entries);
        Assert.Empty(history.SelectedEntries);
        Assert.Null(history.SelectedEntry);
        Assert.Null(history.SelectionNotice);
        Assert.Empty(history.PendingRestoreShas);
        Assert.Null(history.DiffLines);
        Assert.False(history.IsOpen);
        Assert.False(history.CanSelectFirst);

        history.Dispose();
        history.Dispose();
        Assert.Empty(history.Entries);
        Assert.Empty(history.SelectedEntries);
        Assert.Null(history.SelectedEntry);
        Assert.Null(history.SelectionNotice);
        Assert.Null(history.DiffLines);
        Assert.False(history.IsOpen);
        Assert.Equal(string.Empty, history.DiffHeader);
        await history.OpenAsync(Query);
        await history.RetryAsync();
        await history.SetSelectionAsync([]);
        Assert.Equal(string.Empty, history.DiffHeader);
        Assert.Single(source.Queries);
    }

    [Theory]
    [InlineData(BoundedDiffStatus.LimitExceeded, "Diff is too large to display.")]
    [InlineData(BoundedDiffStatus.TimedOut, "Diff took too long. Try again.")]
    public async Task BoundedDiff_LimitOrTimeout_ShowsMessageForCommitAndComparison(
        BoundedDiffStatus status,
        string expected)
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange(MakeCommits(2));
        script.Complete();
        await history.OpenAsync(Query);
        diff.BoundedHandler = (_, _, _) => Task.FromResult(new BoundedDiffResult(status, []));

        await history.SetSelectionAsync([history.Entries[0]]);
        Assert.Equal(expected, history.DiffHeader);
        Assert.Empty(history.DiffLines!);
        Assert.Null(history.DiffHiddenNotice);
        Assert.False(history.IsDiffOutdated);

        await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);
        Assert.Equal(expected, history.DiffHeader);
        Assert.Empty(history.DiffLines!);
        Assert.Null(history.DiffHiddenNotice);
        Assert.Equal(2, diff.Calls.Count);
    }

    [Fact]
    public async Task ExactFallback_UsesSameBudget_AndNewAttemptUsesNewBudget()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange(MakeCommits(2));
        script.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([]);
        var budgets = new List<PatchReadBudget>();
        diff.BoundedHandler = (call, budget, _) =>
        {
            budgets.Add(budget);
            return Task.FromResult(call.Whitespace == DiffWhitespace.Exact
                ? new BoundedDiffResult(BoundedDiffStatus.Complete, [TextFile("a.txt", [Added("hidden line")])])
                : new BoundedDiffResult(BoundedDiffStatus.Complete, [TextFile("a.txt", [])]));
        };
        history.Whitespace = DiffWhitespace.IgnoreAll;

        await history.SetSelectionAsync([history.Entries[0]]);

        Assert.Equal(2, budgets.Count);
        Assert.Same(budgets[0], budgets[1]);
        Assert.Contains(history.DiffLines!, WhitespaceDiff.IsHiddenLine);
        Assert.Equal(WhitespaceDiff.HiddenNotice, history.DiffHiddenNotice);
        Assert.Equal(2, diff.Calls.Count);
        Assert.True(diff.Calls[0].Budget is not null);

        history.Whitespace = DiffWhitespace.Exact;
        await ui.WaitForObservedAsync();

        Assert.Equal(3, budgets.Count);
        Assert.NotSame(budgets[0], budgets[2]);
        Assert.DoesNotContain(history.DiffLines!, WhitespaceDiff.IsHiddenLine);
        Assert.Null(history.DiffHiddenNotice);
    }

    [Theory]
    [InlineData(BoundedDiffStatus.LimitExceeded, "Diff is too large to display.")]
    [InlineData(BoundedDiffStatus.TimedOut, "Diff took too long. Try again.")]
    public async Task ExactFallback_StatusOverridesVisibleComplete(BoundedDiffStatus status, string expected)
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange(MakeCommits(2));
        script.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([]);
        var budgets = new List<PatchReadBudget>();
        diff.BoundedHandler = (call, budget, _) =>
        {
            budgets.Add(budget);
            return Task.FromResult(call.Whitespace == DiffWhitespace.Exact
                ? new BoundedDiffResult(status, [])
                : new BoundedDiffResult(BoundedDiffStatus.Complete, [TextFile("a.txt", [])]));
        };
        history.Whitespace = DiffWhitespace.IgnoreAll;

        await history.SetSelectionAsync([history.Entries[0]]);

        Assert.Equal(expected, history.DiffHeader);
        Assert.Empty(history.DiffLines!);
        Assert.Null(history.DiffHiddenNotice);
        Assert.Equal(2, budgets.Count);
        Assert.Same(budgets[0], budgets[1]);
        Assert.Equal(2, diff.Calls.Count);
    }

    [Fact]
    public async Task BoundedDiff_Cancellation_DoesNotShowAnErrorOrPartialResult()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange(MakeCommits(2));
        script.Complete();
        await history.OpenAsync(Query);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        diff.BoundedHandler = async (_, _, token) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return new BoundedDiffResult(BoundedDiffStatus.Complete, []);
        };

        var loading = history.SetSelectionAsync([history.Entries[0]]);
        await started.Task;
        history.Close();
        await loading.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal("Select a commit to view changes.", history.DiffHeader);
        Assert.Null(history.DiffLines);
        Assert.Null(history.DiffHiddenNotice);
        Assert.False(history.IsOpen);
    }

    [Fact]
    public async Task FolderDiff_UsesChangesAndExactBudget_ForPerFileHiddenAndBinary()
    {
        var query = new PathHistoryQuery("HEAD", "dir", IsFolder: true);
        var ui = new InlineUiDispatcher();
        var source = new ScriptedSource();
        var diff = new FakeDiff();
        var changesCalls = 0;
        using var history = Create(
            ui,
            source,
            diff,
            commitChanges: (_, _) =>
            {
                changesCalls++;
                return Task.FromResult<IReadOnlyList<FileChange>>(
                [
                    new FileChange("dir/a.txt", null, FileChangeStatus.Modified, false),
                    new FileChange("dir/b.bin", null, FileChangeStatus.Modified, false),
                    new FileChange("other.txt", null, FileChangeStatus.Modified, false),
                ]);
            });
        var script = source.AddScript(query);
        script.Emit(WithSha(0, new string('1', 40), "dir"));
        script.Complete();
        await history.OpenAsync(query);
        await history.SetSelectionAsync([]);
        history.Whitespace = DiffWhitespace.IgnoreAll;
        var budgets = new List<PatchReadBudget>();
        diff.BoundedHandler = (call, budget, _) =>
        {
            budgets.Add(budget);
            var a = call.Whitespace == DiffWhitespace.Exact
                ? TextFile("dir/a.txt", [Added("hidden line")])
                : TextFile("dir/a.txt", []);
            var binary = new DiffFile("dir/b.bin", "dir/b.bin", true, false, false, false, []);
            return Task.FromResult(new BoundedDiffResult(BoundedDiffStatus.Complete, [a, binary]));
        };

        await history.SetSelectionAsync([history.Entries[0]]);

        Assert.Equal(1, changesCalls);
        Assert.Equal(2, budgets.Count);
        Assert.Same(budgets[0], budgets[1]);
        var headers = history.DiffLines!.Where(line => line.Kind == DiffLineKind.FileHeader).Select(line => line.Text).ToArray();
        Assert.Equal(["dir/a.txt", "dir/b.bin"], headers);
        Assert.Contains(history.DiffLines!, WhitespaceDiff.IsHiddenLine);
        Assert.Contains(history.DiffLines!, line => line.Text == "Binary file");
        Assert.Equal(WhitespaceDiff.SomeHiddenNotice, history.DiffHiddenNotice);
        Assert.Equal(2, diff.Calls.Count);
    }

    [Fact]
    public async Task FolderDiff_MetadataReadTimesOut_ShowsTimeoutWithoutDiffRequests()
    {
        var query = new PathHistoryQuery("HEAD", "dir", IsFolder: true);
        var ui = new InlineUiDispatcher();
        var source = new ScriptedSource();
        var diff = new FakeDiff();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PatchReadBudget? created = null;
        using var history = Create(
            ui,
            source,
            diff,
            commitChanges: async (_, token) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                catch (OperationCanceledException)
                {
                    canceled.TrySetResult();
                    throw;
                }

                return [];
            },
            createBudget: () => created = new PatchReadBudget(timeout: TimeSpan.FromMilliseconds(100)));
        var script = source.AddScript(query);
        script.Emit(WithSha(0, new string('1', 40), "dir"));
        script.Complete();
        await history.OpenAsync(query);
        await history.SetSelectionAsync([]);
        history.Whitespace = DiffWhitespace.IgnoreAll;

        var loading = history.SetSelectionAsync([history.Entries[0]]);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await loading.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.True(canceled.Task.IsCompleted);
        Assert.NotNull(created);
        Assert.True(created!.IsTimedOut);
        Assert.Equal("Diff took too long. Try again.", history.DiffHeader);
        Assert.Empty(history.DiffLines!);
        Assert.Null(history.DiffHiddenNotice);
        Assert.Empty(diff.Calls);
    }

    [Fact]
    public async Task FolderDiff_MetadataReadCanceledByUser_IsNotATimeout()
    {
        var query = new PathHistoryQuery("HEAD", "dir", IsFolder: true);
        var ui = new InlineUiDispatcher();
        var source = new ScriptedSource();
        var diff = new FakeDiff();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var history = Create(
            ui,
            source,
            diff,
            commitChanges: async (_, token) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
                return [];
            });
        var script = source.AddScript(query);
        script.Emit(WithSha(0, new string('1', 40), "dir"));
        script.Complete();
        await history.OpenAsync(query);
        await history.SetSelectionAsync([]);
        history.Whitespace = DiffWhitespace.IgnoreAll;

        var loading = history.SetSelectionAsync([history.Entries[0]]);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        history.Close();
        await loading.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal("Select a commit to view changes.", history.DiffHeader);
        Assert.Null(history.DiffLines);
        Assert.Empty(diff.Calls);
    }

    private static (FileHistoryViewModel History, InlineUiDispatcher Ui, ScriptedSource Source, FakeDiff Diff) Create()
    {
        var ui = new InlineUiDispatcher();
        var source = new ScriptedSource();
        var diff = new FakeDiff();
        var history = Create(ui, source, diff);
        return (history, ui, source, diff);
    }

    private static FileHistoryViewModel Create(
        InlineUiDispatcher ui,
        ScriptedSource source,
        FakeDiff diff,
        Func<string, CancellationToken, Task<IReadOnlyList<FileChange>>>? commitChanges = null,
        Func<PatchReadBudget>? createBudget = null) =>
        new(
            session: null,
            ui,
            syntax: null,
            fileLog: null,
            isCovered: () => false,
            historySource: source.Read,
            batchDelay: NeverDelay,
            clock: () => DateTimeOffset.UnixEpoch,
            commitDiff: diff.Commit,
            comparisonDiff: diff.Compare,
            commitChanges: commitChanges,
            createBudget: createBudget);

    private static DiffFile TextFile(string path, DiffLine[] lines) =>
        new(
            path,
            path,
            false,
            false,
            false,
            false,
            lines.Length == 0 ? [] : [new DiffHunk("@@ -1 +1 @@", lines)],
            OldBlobId: "old-" + path,
            NewBlobId: "new-" + path);

    private static DiffLine Added(string text) => new(DiffLineKind.Added, null, 1, text);

    private static Task NeverDelay(TimeSpan interval, CancellationToken token)
    {
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        token.Register(() => never.TrySetCanceled(token));
        return never.Task;
    }

    private static FileHistoryCommit[] MakeCommits(int count, string path = "a.txt", int start = 0)
    {
        var commits = new FileHistoryCommit[count];
        for (var i = 0; i < count; i++)
        {
            var index = start + i;
            commits[i] = WithSha(index, $"{index:D40}", path);
        }

        return commits;
    }

    private static FileHistoryCommit WithSha(int subjectIndex, string sha, string path = "a.txt") =>
        new(
            new Commit(
                sha,
                [],
                $"Author {subjectIndex}",
                "author@example.com",
                DateTimeOffset.UnixEpoch.AddMinutes(subjectIndex),
                $"Commit {subjectIndex}"),
            path);

    private static IReadOnlyList<DiffFile> DefaultDiff(string label) =>
        [
            new DiffFile(
                "a.txt",
                "a.txt",
                false,
                false,
                false,
                false,
                [
                    new DiffHunk(
                        "@@ -1 +1 @@",
                        [
                            new DiffLine(DiffLineKind.Context, 1, 1, "old"),
                            new DiffLine(DiffLineKind.Added, null, 1, $"content {label}"),
                        ]),
                ]),
        ];

    private static Task WaitForSummaryAsync(FileHistoryViewModel history, string expected)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyChangedEventHandler? handler = null;
        handler = (_, e) =>
        {
            if (e.PropertyName == nameof(FileHistoryViewModel.Summary) && history.Summary == expected)
            {
                history.PropertyChanged -= handler;
                done.TrySetResult();
            }
        };
        history.PropertyChanged += handler;
        if (history.Summary == expected)
        {
            history.PropertyChanged -= handler;
            done.TrySetResult();
        }

        return done.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed record DiffCall(
        bool IsComparison,
        string From,
        string To,
        string? Path,
        string? OldPath,
        DiffWhitespace Whitespace)
    {
        public PatchReadBudget? Budget { get; init; }
    }

    private sealed class FakeDiff
    {
        private readonly object _gate = new();
        private readonly List<DiffCall> _calls = [];

        public IReadOnlyList<DiffCall> Calls
        {
            get
            {
                lock (_gate)
                {
                    return _calls.ToArray();
                }
            }
        }

        public Func<DiffCall, CancellationToken, Task<IReadOnlyList<DiffFile>>>? Handler { get; set; }

        public Func<DiffCall, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? BoundedHandler { get; set; }

        public Task<BoundedDiffResult> Commit(
            string sha,
            string? path,
            string? oldPath,
            DiffWhitespace whitespace,
            PatchReadBudget budget,
            CancellationToken token)
        {
            var call = new DiffCall(false, sha, string.Empty, path, oldPath, whitespace) { Budget = budget };
            lock (_gate)
            {
                _calls.Add(call);
            }

            if (BoundedHandler is not null)
            {
                return BoundedHandler(call, budget, token);
            }

            return Wrap(Handler is null ? Task.FromResult(DefaultDiff(sha)) : Handler(call, token));
        }

        public Task<BoundedDiffResult> Compare(
            string fromSha,
            string toSha,
            string? path,
            string? oldPath,
            DiffWhitespace whitespace,
            PatchReadBudget budget,
            CancellationToken token)
        {
            var call = new DiffCall(true, fromSha, toSha, path, oldPath, whitespace) { Budget = budget };
            lock (_gate)
            {
                _calls.Add(call);
            }

            if (BoundedHandler is not null)
            {
                return BoundedHandler(call, budget, token);
            }

            return Wrap(Handler is null ? Task.FromResult(DefaultDiff(toSha)) : Handler(call, token));
        }

        private static async Task<BoundedDiffResult> Wrap(Task<IReadOnlyList<DiffFile>> files) =>
            new(BoundedDiffStatus.Complete, await files);
    }

    private sealed class ScriptedSource
    {
        private readonly object _gate = new();
        private readonly Dictionary<PathHistoryQuery, Queue<Script>> _scripts = new();
        private readonly List<PathHistoryQuery> _queries = [];
        private int _calls;

        public int Calls
        {
            get
            {
                lock (_gate)
                {
                    return _calls;
                }
            }
        }

        public IReadOnlyList<PathHistoryQuery> Queries
        {
            get
            {
                lock (_gate)
                {
                    return _queries.ToArray();
                }
            }
        }

        public Script AddScript(PathHistoryQuery query)
        {
            var script = new Script();
            lock (_gate)
            {
                if (!_scripts.TryGetValue(query, out var queue))
                {
                    queue = new Queue<Script>();
                    _scripts[query] = queue;
                }

                queue.Enqueue(script);
            }

            return script;
        }

        public IAsyncEnumerable<FileHistoryCommit> Read(PathHistoryQuery query, CancellationToken token)
        {
            Script script;
            lock (_gate)
            {
                _calls++;
                _queries.Add(query);
                if (!_scripts.TryGetValue(query, out var queue) || queue.Count == 0)
                {
                    throw new InvalidOperationException("No script is queued for the query.");
                }

                script = queue.Dequeue();
            }

            return ReadCore(script, token);
        }

        private static async IAsyncEnumerable<FileHistoryCommit> ReadCore(
            Script script,
            [EnumeratorCancellation] CancellationToken token)
        {
            while (true)
            {
                var message = await script.ReadAsync(token).ConfigureAwait(false);
                if (message.IsEnd)
                {
                    yield break;
                }

                if (message.Error is not null)
                {
                    throw message.Error;
                }

                yield return message.Commit!;
            }
        }
    }

    private sealed class Script
    {
        private readonly Channel<HistoryMessage> _channel = Channel.CreateUnbounded<HistoryMessage>();

        public void Emit(FileHistoryCommit commit) => _channel.Writer.TryWrite(HistoryMessage.Item(commit));

        public void EmitRange(IEnumerable<FileHistoryCommit> commits)
        {
            foreach (var commit in commits)
            {
                Emit(commit);
            }
        }

        public void Complete() => _channel.Writer.TryWrite(HistoryMessage.Completed());

        public void Fail(Exception exception) => _channel.Writer.TryWrite(HistoryMessage.Failure(exception));

        public ValueTask<HistoryMessage> ReadAsync(CancellationToken token) =>
            _channel.Reader.ReadAsync(token);
    }

    private sealed record HistoryMessage(FileHistoryCommit? Commit, Exception? Error, bool IsEnd)
    {
        public static HistoryMessage Item(FileHistoryCommit commit) => new(commit, null, false);

        public static HistoryMessage Failure(Exception error) => new(null, error, false);

        public static HistoryMessage Completed() => new(null, null, true);
    }
}
