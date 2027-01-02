using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;

namespace Woodpile.Tests.App;

public sealed class FileHistoryBlamePinTests
{
    private static readonly PathHistoryQuery Query = new("HEAD", "a.txt", IsFolder: false);

    [Fact]
    public async Task ShowBlameCommit_FoundImmediately_SelectsRowUsesEntryPathsAndDoesNotIncreaseIntent()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var target = Sha(2);
        var script = source.AddScript(Query);
        var commits = new[]
        {
            HistoryCommit(1, "entry-1.txt", "entry-1-old.txt"),
            HistoryCommit(target, "entry-new.txt", "entry-old.txt"),
            HistoryCommit(3, "entry-3.txt"),
        };
        script.EmitRange(commits);
        script.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[2]]);
        var intentBefore = history.CaptureRestoreState().SelectionIntentVersion;
        var callsBefore = diff.Calls.Count;
        var scrolls = new List<FileHistoryScrollRestore>();
        history.ScrollRestoreRequested += (_, request) => scrolls.Add(request);
        var commit = Blame(target, "blame-path.txt", "blame-old.txt");

        await history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);

        Assert.False(history.IsBlamePinned);
        Assert.False(history.CanReturnToHistory);
        Assert.Null(history.SelectionNotice);
        var selected = Assert.Single(history.SelectedEntries);
        Assert.Equal(target, selected.Sha);
        Assert.Same(history.Entries[1], selected);
        Assert.Equal(intentBefore, history.CaptureRestoreState().SelectionIntentVersion);
        Assert.Equal(callsBefore + 1, diff.Calls.Count);
        var call = diff.Calls[^1];
        Assert.False(call.IsComparison);
        Assert.Equal(target, call.From);
        Assert.Equal("entry-new.txt", call.Path);
        Assert.Equal("entry-old.txt", call.OldPath);
        Assert.Equal($"Changes in a.txt (file): {selected.ShortSha} {selected.Subject}", history.DiffHeader);
        var scroll = Assert.Single(scrolls);
        Assert.False(scroll.IsNearest);
        Assert.Equal(target, scroll.Target.Sha);
        Assert.Equal(1, scroll.Target.Index);
    }

    [Fact]
    public async Task ShowBlameCommit_ControlCharactersInPath_AreEscapedInPinnedHeaderOnly()
    {
        var (history, _, source, diff) = Create();
        using var _ = history;
        var target = Sha(88);
        var script = source.AddScript(Query);
        script.Complete();
        await history.OpenAsync(Query);
        var path = "hist/a\nb.txt";
        var previousPath = "hist/old\tb.txt";
        var commit = Blame(target, path, previousPath);

        await history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);

        var call = Assert.Single(diff.Calls);
        Assert.Equal(path, call.Path);
        Assert.Equal(previousPath, call.OldPath);
        Assert.Equal(
            $"Changes in hist/a\\nb.txt (file): {commit.ShortSha} {commit.Summary}",
            history.DiffHeader);
    }

    [Fact]
    public async Task ShowBlameCommit_FoundLaterInBatch_KeepsPinWhileLocatingThenUsesEntryPaths()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var target = Sha(42);
        var script = source.AddScript(Query);
        var commit = Blame(target, "hist/new.txt", "hist/old.txt");
        var pinTask = history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);
        var scrolls = new List<FileHistoryScrollRestore>();
        history.ScrollRestoreRequested += (_, request) => scrolls.Add(request);

        Assert.True(history.IsBlamePinned);
        Assert.True(history.CanReturnToHistory);
        Assert.Empty(history.Entries);
        Assert.Empty(history.SelectedEntries);
        Assert.False(history.CanSelectFirst);
        Assert.Equal($"Locating {commit.ShortSha} in this history…", history.SelectionNotice);
        var pinnedCallBeforeBatch = Assert.Single(diff.Calls);
        Assert.Equal(target, pinnedCallBeforeBatch.From);
        Assert.Equal("hist/new.txt", pinnedCallBeforeBatch.Path);
        Assert.Equal("hist/old.txt", pinnedCallBeforeBatch.OldPath);
        Assert.Equal($"Changes in hist/new.txt (file): {commit.ShortSha} {commit.Summary}", history.DiffHeader);
        Assert.NotNull(history.DiffLines);

        script.Emit(HistoryCommit(1, "other.txt"));
        await WaitUntilAsync(() =>
            history.Entries.Count == 1
            && history.IsBlamePinned
            && history.CanReturnToHistory
            && history.SelectedEntries.Count == 0
            && history.SelectionNotice == $"Locating {commit.ShortSha} in this history…");

        Assert.True(history.IsBlamePinned);
        Assert.Empty(history.SelectedEntries);
        Assert.Equal($"Locating {commit.ShortSha} in this history…", history.SelectionNotice);
        Assert.Single(diff.Calls);

        script.Emit(HistoryCommit(target, "entry-new.txt", "entry-old.txt"));
        script.Complete();
        await pinTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() =>
            history.Entries.Count == 2
            && history.HasReachedEnd
            && !history.IsLoading
            && !history.IsBlamePinned
            && !history.CanReturnToHistory
            && history.SelectedEntries.Count == 1
            && history.SelectedEntries[0].Sha == target
            && history.SelectionNotice is null
            && history.DiffHeader.StartsWith("Changes in a.txt (file): ", StringComparison.Ordinal)
            && diff.Calls.Count >= 2
            && scrolls.Count == 1);

        Assert.False(history.IsBlamePinned);
        Assert.False(history.CanReturnToHistory);
        Assert.Null(history.SelectionNotice);
        var selected = Assert.Single(history.SelectedEntries);
        Assert.Equal(target, selected.Sha);
        Assert.Equal(1, history.Entries.IndexOfSha(target));
        var entryCall = diff.Calls[^1];
        Assert.Equal(target, entryCall.From);
        Assert.Equal("entry-new.txt", entryCall.Path);
        Assert.Equal("entry-old.txt", entryCall.OldPath);
        Assert.Equal($"Changes in a.txt (file): {selected.ShortSha} {selected.Subject}", history.DiffHeader);
        var scroll = Assert.Single(scrolls);
        Assert.Equal(target, scroll.Target.Sha);
        Assert.Equal(1, scroll.Target.Index);
    }

    [Fact]
    public async Task ShowBlameCommit_NotListedAtEof_KeepsPinnedDiffAndChangesNothingElse()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var target = Sha(99);
        var script = source.AddScript(Query);
        script.EmitRange([HistoryCommit(1), HistoryCommit(2)]);
        script.Complete();
        var commit = Blame(target, "hist/a.txt", "hist/old-a.txt");

        await history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);

        Assert.True(history.IsBlamePinned);
        Assert.True(history.CanReturnToHistory);
        Assert.Equal(2, history.Entries.Count);
        Assert.Equal([Sha(1), Sha(2)], history.Entries.Select(entry => entry.Sha));
        Assert.Empty(history.SelectedEntries);
        Assert.Null(history.SelectedEntry);
        Assert.False(history.CanSelectFirst);
        Assert.Equal($"Commit {commit.ShortSha} from Blame is not listed in this path history.", history.SelectionNotice);
        Assert.Equal($"Changes in hist/a.txt (file): {commit.ShortSha} {commit.Summary}", history.DiffHeader);
        Assert.NotNull(history.DiffLines);
        var call = Assert.Single(diff.Calls);
        Assert.Equal(target, call.From);
        Assert.Equal("hist/a.txt", call.Path);
        Assert.Equal("hist/old-a.txt", call.OldPath);
    }

    [Fact]
    public async Task ShowBlameCommit_ErrorBeforeEof_DoesNotClaimMissingCommit()
    {
        var (history, _, source, diff) = Create();
        using var _ = history;
        var target = Sha(99);
        var script = source.AddScript(Query);
        script.Emit(HistoryCommit(1));
        script.Fail(new InvalidOperationException("broken"));
        var commit = Blame(target);

        await history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);

        Assert.True(history.IsBlamePinned);
        Assert.True(history.CanRetry);
        Assert.False(history.HasReachedEnd);
        Assert.Single(history.Entries);
        Assert.Empty(history.SelectedEntries);
        Assert.Null(history.SelectionNotice);
        Assert.Equal($"Changes in a.txt (file): {commit.ShortSha} {commit.Summary}", history.DiffHeader);
        Assert.NotNull(history.DiffLines);
        Assert.Equal(target, Assert.Single(diff.Calls).From);
    }

    [Fact]
    public async Task ShowBlameCommit_CancelledTokenBeforeEof_DropsPinWithoutClaimingMissingCommit()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        using var cancellation = new CancellationTokenSource();
        var script = source.AddScript(Query);
        var commit = Blame(Sha(77), "hist/a.txt");
        var pinTask = history.ShowBlameCommitAsync(Query, commit, cancellation.Token);
        script.Emit(HistoryCommit(1));
        await WaitUntilAsync(() =>
            history.Entries.Count == 1
            && history.IsBlamePinned
            && history.SelectedEntries.Count == 0
            && history.SelectionNotice == $"Locating {commit.ShortSha} in this history…");
        Assert.True(history.IsBlamePinned);
        Assert.Equal($"Locating {commit.ShortSha} in this history…", history.SelectionNotice);

        cancellation.Cancel();
        script.Emit(HistoryCommit(77));
        script.Complete();
        await pinTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.False(history.IsBlamePinned);
        Assert.False(history.CanReturnToHistory);
        Assert.Null(history.SelectionNotice);
        Assert.Equal(2, history.Entries.Count);
        Assert.Empty(history.SelectedEntries);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManualSelectionOrClearDuringPin_DropsPinAndIgnoresLateLocate(bool clear)
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var target = Sha(77);
        var script = source.AddScript(Query);
        var commit = Blame(target, "hist/a.txt");
        var pinTask = history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);
        script.Emit(HistoryCommit(1));
        await WaitUntilAsync(() =>
            history.Entries.Count == 1
            && history.IsBlamePinned
            && history.SelectedEntries.Count == 0
            && history.SelectionNotice == $"Locating {commit.ShortSha} in this history…");

        await history.SetSelectionAsync(clear ? [] : [history.Entries[0]]);

        Assert.False(history.IsBlamePinned);
        Assert.False(history.CanReturnToHistory);
        Assert.Null(history.SelectionNotice);
        string[] expected = clear ? [] : [Sha(1)];
        Assert.Equal(expected, history.SelectedEntries.Select(entry => entry.Sha));

        script.Emit(HistoryCommit(target));
        script.Complete();
        await pinTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() =>
            history.Entries.Count == 2
            && history.HasReachedEnd
            && !history.IsLoading
            && !history.IsBlamePinned
            && !history.CanReturnToHistory
            && history.SelectionNotice is null
            && history.SelectedEntries.Select(entry => entry.Sha).SequenceEqual(expected)
            && history.SelectedEntry?.Sha != target
            && !history.DiffHeader.Contains("from Blame", StringComparison.Ordinal));

        Assert.False(history.IsBlamePinned);
        Assert.Equal(expected, history.SelectedEntries.Select(entry => entry.Sha));
        Assert.NotEqual(target, history.SelectedEntry?.Sha);
        Assert.DoesNotContain(history.DiffHeader, "from Blame");
    }

    [Fact]
    public async Task UserScrollDuringPin_DoesNotStealSelectionOrScrollWhenCommitArrives()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var target = Sha(77);
        var script = source.AddScript(Query);
        var commit = Blame(target, "hist/a.txt", "hist/old.txt");
        var pinTask = history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);
        var scrolls = new List<FileHistoryScrollRestore>();
        history.ScrollRestoreRequested += (_, request) => scrolls.Add(request);
        script.Emit(HistoryCommit(1));
        await WaitUntilAsync(() =>
            history.Entries.Count == 1
            && history.IsBlamePinned
            && history.SelectedEntries.Count == 0
            && history.SelectionNotice == $"Locating {commit.ShortSha} in this history…");
        var pinnedHeader = history.DiffHeader;
        var diffCalls = diff.Calls.Count;

        history.NotifyUserScrolled();
        script.Emit(HistoryCommit(target));
        script.Complete();
        await pinTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() =>
            history.Entries.Count == 2
            && history.HasReachedEnd
            && !history.IsLoading
            && history.IsBlamePinned
            && history.CanReturnToHistory
            && history.SelectedEntries.Count == 0
            && history.SelectionNotice is null
            && scrolls.Count == 0
            && history.DiffHeader == pinnedHeader
            && diff.Calls.Count == diffCalls);

        Assert.True(history.IsBlamePinned);
        Assert.True(history.CanReturnToHistory);
        Assert.Empty(history.SelectedEntries);
        Assert.Null(history.SelectionNotice);
        Assert.Empty(scrolls);
        Assert.Equal(pinnedHeader, history.DiffHeader);
        Assert.Equal(diffCalls, diff.Calls.Count);
    }

    [Fact]
    public async Task ReturnToHistory_RestoresPreviousSelectionAnchorAndDiff()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange([HistoryCommit(1), HistoryCommit(2), HistoryCommit(3)]);
        script.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0], history.Entries[2]]);
        var firstCall = diff.Calls[^1];
        string[] selectedShas = [history.Entries[0].Sha, history.Entries[2].Sha];
        history.FirstVisibleEntry = () => new FileHistoryPlace(history.Entries[0].Sha, 15.5, 0);
        var scrolls = new List<FileHistoryScrollRestore>();
        history.ScrollRestoreRequested += (_, request) => scrolls.Add(request);
        var commit = Blame(Sha(88), "hist/a.txt");

        await history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);
        Assert.True(history.IsBlamePinned);
        Assert.Empty(history.SelectedEntries);
        Assert.Equal($"Commit {commit.ShortSha} from Blame is not listed in this path history.", history.SelectionNotice);
        Assert.Equal($"Changes in hist/a.txt (file): {commit.ShortSha} {commit.Summary}", history.DiffHeader);

        await history.ReturnToHistoryAsync();

        Assert.False(history.IsBlamePinned);
        Assert.False(history.CanReturnToHistory);
        Assert.Null(history.SelectionNotice);
        Assert.Equal(selectedShas, history.SelectedEntries.Select(entry => entry.Sha));
        Assert.StartsWith("Compare a.txt (file): ", history.DiffHeader);
        var comparison = diff.Calls[^1];
        Assert.True(comparison.IsComparison);
        Assert.Equal(firstCall.From, comparison.From);
        Assert.Equal(firstCall.To, comparison.To);
        var scroll = Assert.Single(scrolls);
        Assert.False(scroll.IsNearest);
        Assert.Equal(selectedShas[0], scroll.Target.Sha);
        Assert.Equal(15.5, scroll.Target.Offset);
        Assert.Equal(0, scroll.Target.Index);

        await history.ReturnToHistoryAsync();
        Assert.Equal(selectedShas, history.SelectedEntries.Select(entry => entry.Sha));
    }

    [Fact]
    public async Task ReturnToHistory_WithEmptyPreviousSelection_ShowsPromptWithoutAutoSelect()
    {
        var (history, _, source, _) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange([HistoryCommit(1), HistoryCommit(2)]);
        script.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([]);
        await history.ShowBlameCommitAsync(Query, Blame(Sha(88)), TestContext.Current.CancellationToken);

        await history.ReturnToHistoryAsync();

        Assert.False(history.IsBlamePinned);
        Assert.Empty(history.SelectedEntries);
        Assert.Null(history.SelectedEntry);
        Assert.Equal("Select a commit to view changes.", history.DiffHeader);
        Assert.Null(history.DiffLines);
        Assert.Null(history.SelectionNotice);
        Assert.True(history.CanSelectFirst);
    }

    [Fact]
    public async Task ReturnToHistory_AfterResetOrQueryChange_IsNoOpWithoutRestore()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var first = source.AddScript(Query);
        first.EmitRange([HistoryCommit(1), HistoryCommit(2)]);
        first.Complete();
        await history.OpenAsync(Query);
        await history.SetSelectionAsync([history.Entries[0]]);
        await history.ShowBlameCommitAsync(Query, Blame(Sha(88)), TestContext.Current.CancellationToken);
        Assert.True(history.IsBlamePinned);

        history.ResetContext();

        Assert.False(history.IsBlamePinned);
        Assert.False(history.CanReturnToHistory);
        Assert.Empty(history.Entries);
        Assert.Empty(history.SelectedEntries);
        Assert.Null(history.SelectionNotice);
        Assert.Equal("Select a commit to view changes.", history.DiffHeader);
        Assert.Null(history.DiffLines);
        var callsAfterReset = diff.Calls.Count;
        await history.ReturnToHistoryAsync();
        Assert.Empty(history.SelectedEntries);
        Assert.Equal("Select a commit to view changes.", history.DiffHeader);
        Assert.Equal(callsAfterReset, diff.Calls.Count);

        var (changed, changedUi, changedSource, changedDiff) = Create();
        using var __ = changed;
        var changedScript = changedSource.AddScript(Query);
        changedScript.EmitRange([HistoryCommit(1), HistoryCommit(2)]);
        changedScript.Complete();
        await changed.OpenAsync(Query);
        await changed.SetSelectionAsync([changed.Entries[0]]);
        await changed.ShowBlameCommitAsync(Query, Blame(Sha(88)), TestContext.Current.CancellationToken);
        var otherQuery = new PathHistoryQuery("HEAD", "b.txt", IsFolder: false);
        var otherScript = changedSource.AddScript(otherQuery);
        otherScript.Emit(HistoryCommit(5, "b.txt"));
        otherScript.Complete();

        await changed.OpenAsync(otherQuery);
        await changed.LoadPendingAutoSelectionDiffAsync();
        await changed.ReturnToHistoryAsync();

        Assert.False(changed.IsBlamePinned);
        Assert.Null(changed.SelectionNotice);
        Assert.Equal([Sha(5)], changed.SelectedEntries.Select(entry => entry.Sha));
        var changedEntry = changed.Entries[0];
        Assert.Equal($"Changes in b.txt (file): {changedEntry.ShortSha} {changedEntry.Subject}", changed.DiffHeader);
        Assert.Equal("b.txt", changedDiff.Calls[^1].Path);
    }

    [Fact]
    public async Task PinnedCommitWithUnknownPath_ShowsPathErrorWithoutWholeCommitDiff()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange([HistoryCommit(1)]);
        script.Complete();
        await history.OpenAsync(Query);
        var commit = Blame(Sha(88), string.Empty);

        await history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);

        Assert.True(history.IsBlamePinned);
        Assert.True(history.CanReturnToHistory);
        Assert.Empty(diff.Calls);
        Assert.Equal("The file path for this commit is not available.", history.DiffHeader);
        Assert.NotNull(history.DiffLines);
        Assert.Empty(history.DiffLines!);
        Assert.Null(history.DiffHiddenNotice);
        Assert.DoesNotContain("No changes", history.DiffLines!.Select(line => line.Text));
    }

    [Fact]
    public async Task PinnedCommit_IgnoresPreviousPathEqualToPath()
    {
        var (history, _, source, diff) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange([HistoryCommit(1)]);
        script.Complete();
        await history.OpenAsync(Query);
        var commit = Blame(Sha(88), "hist/a.txt", previousPath: "hist/a.txt");

        await history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);

        var call = Assert.Single(diff.Calls);
        Assert.Equal("hist/a.txt", call.Path);
        Assert.Null(call.OldPath);
        Assert.Equal($"Changes in hist/a.txt (file): {commit.ShortSha} {commit.Summary}", history.DiffHeader);
    }

    [Fact]
    public async Task WhitespaceChange_ReloadsPinnedDiffWithNewBudget()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange([HistoryCommit(1)]);
        script.Complete();
        await history.OpenAsync(Query);
        var commit = Blame(Sha(88), "hist/a.txt", "hist/old-a.txt");
        await history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);
        Assert.True(history.IsBlamePinned);
        Assert.Single(diff.Calls);

        history.Whitespace = DiffWhitespace.IgnoreAll;
        await ui.WaitForObservedAsync();

        Assert.Equal(2, diff.Calls.Count);
        var first = diff.Calls[0];
        var second = diff.Calls[1];
        Assert.Equal(commit.Sha, second.From);
        Assert.Equal("hist/a.txt", second.Path);
        Assert.Equal("hist/old-a.txt", second.OldPath);
        Assert.Equal(DiffWhitespace.IgnoreAll, second.Whitespace);
        Assert.NotSame(first.Budget, second.Budget);
        Assert.True(history.IsBlamePinned);
        Assert.Equal($"Changes in hist/a.txt (file): {commit.ShortSha} {commit.Summary}", history.DiffHeader);
    }

    [Fact]
    public async Task PinnedOnSameQuery_RefreshClearsPinAndDoesNotKeepPinnedDiff()
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var first = source.AddScript(Query);
        first.EmitRange([HistoryCommit(1), HistoryCommit(2)]);
        first.Complete();
        await history.OpenAsync(Query);
        var commit = Blame(Sha(88), "hist/a.txt");
        await history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);
        Assert.True(history.IsBlamePinned);
        Assert.Equal($"Changes in hist/a.txt (file): {commit.ShortSha} {commit.Summary}", history.DiffHeader);

        var refreshScript = source.AddScript(Query);
        refreshScript.EmitRange([HistoryCommit(3), HistoryCommit(1)]);
        refreshScript.Complete();
        await history.RefreshAsync();

        Assert.False(history.IsBlamePinned);
        Assert.False(history.CanReturnToHistory);
        Assert.Null(history.SelectionNotice);
        Assert.Empty(history.SelectedEntries);
        Assert.Equal("Select a commit to view changes.", history.DiffHeader);
        Assert.Null(history.DiffLines);
        Assert.Equal([Sha(3), Sha(1)], history.Entries.Select(entry => entry.Sha));
    }

    [Theory]
    [InlineData(BoundedDiffStatus.LimitExceeded, "Diff is too large to display.")]
    [InlineData(BoundedDiffStatus.TimedOut, "Diff took too long. Try again.")]
    public async Task PinnedDiff_LimitOrTimeout_ShowsExactMessageAndKeepsPin(
        BoundedDiffStatus status,
        string expected)
    {
        var (history, ui, source, diff) = Create();
        using var _ = history;
        var script = source.AddScript(Query);
        script.EmitRange([HistoryCommit(1)]);
        script.Complete();
        await history.OpenAsync(Query);
        diff.BoundedHandler = (_, _, _) => Task.FromResult(new BoundedDiffResult(status, []));
        var commit = Blame(Sha(88), "hist/a.txt");

        await history.ShowBlameCommitAsync(Query, commit, TestContext.Current.CancellationToken);

        Assert.Equal(expected, history.DiffHeader);
        Assert.NotNull(history.DiffLines);
        Assert.Empty(history.DiffLines!);
        Assert.Null(history.DiffHiddenNotice);
        Assert.True(history.IsBlamePinned);
        Assert.Equal($"Commit {commit.ShortSha} from Blame is not listed in this path history.", history.SelectionNotice);
        Assert.Single(history.Entries);
        Assert.Empty(history.SelectedEntries);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CloseOrDisposeDuringPin_ClearsPinAndIgnoresLateDiff(bool dispose)
    {
        var (history, ui, source, diff) = Create();
        var script = source.AddScript(Query);
        script.EmitRange([HistoryCommit(1)]);
        script.Complete();
        await history.OpenAsync(Query);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<BoundedDiffResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        diff.BoundedHandler = (_, _, _) =>
        {
            started.TrySetResult();
            return gate.Task;
        };
        var pinTask = history.ShowBlameCommitAsync(Query, Blame(Sha(88), "hist/a.txt"), TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(history.IsBlamePinned);

        if (dispose)
        {
            history.Dispose();
        }
        else
        {
            history.Close();
        }

        Assert.False(history.IsBlamePinned);
        Assert.False(history.CanReturnToHistory);
        Assert.Null(history.SelectionNotice);
        Assert.Null(history.DiffLines);
        Assert.Equal(dispose ? string.Empty : "Select a commit to view changes.", history.DiffHeader);

        gate.SetResult(new BoundedDiffResult(
            BoundedDiffStatus.Complete,
            [TextFile("hist/a.txt", [Added("late")])]));
        await pinTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.False(history.IsBlamePinned);
        Assert.Null(history.DiffLines);
        Assert.Equal(dispose ? string.Empty : "Select a commit to view changes.", history.DiffHeader);
        if (dispose)
        {
            history.Dispose();
        }
    }

    private static (FileHistoryViewModel History, InlineUiDispatcher Ui, ScriptedSource Source, FakeDiff Diff) Create()
    {
        var ui = new InlineUiDispatcher();
        var source = new ScriptedSource();
        var diff = new FakeDiff();
        var history = new FileHistoryViewModel(
            session: null,
            ui,
            syntax: null,
            fileLog: null,
            isCovered: () => false,
            historySource: source.Read,
            batchDelay: FlushDelay,
            clock: () => DateTimeOffset.UnixEpoch,
            commitDiff: diff.Commit,
            comparisonDiff: diff.Compare);
        return (history, ui, source, diff);
    }

    private static Task FlushDelay(TimeSpan interval, CancellationToken token) => Task.CompletedTask;

    private static string Sha(int index) => index.ToString("D40", System.Globalization.CultureInfo.InvariantCulture);

    private static Commit CommitFor(int index, string subject) =>
        new(
            Sha(index),
            [],
            "Author " + index.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "author@example.com",
            DateTimeOffset.UnixEpoch.AddMinutes(index),
            subject);

    private static FileHistoryCommit HistoryCommit(int index, string path = "a.txt", string? oldPath = null) =>
        new(CommitFor(index, $"Commit {index}"), path, oldPath);

    private static FileHistoryCommit HistoryCommit(string sha, string path = "a.txt", string? oldPath = null) =>
        new(
            new Commit(
                sha,
                [],
                "Author",
                "author@example.com",
                DateTimeOffset.UnixEpoch,
                "Commit " + sha[..Math.Min(7, sha.Length)]),
            path,
            oldPath);

    private static BlameCommit Blame(string sha, string path = "a.txt", string? previousPath = null) =>
        new(
            sha,
            "Author",
            "author@example.com",
            DateTimeOffset.UnixEpoch,
            "From blame",
            false,
            null,
            previousPath,
            path);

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

    private static IReadOnlyList<DiffFile> DefaultDiff(string label) =>
        [
            TextFile("a.txt", [new DiffLine(DiffLineKind.Context, 1, 1, "old"), Added("content " + label)]),
        ];

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(5);
        }

        Assert.True(condition(), "The condition was not true before the timeout.");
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

            return Task.FromResult(new BoundedDiffResult(BoundedDiffStatus.Complete, DefaultDiff(sha)));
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

            return Task.FromResult(new BoundedDiffResult(BoundedDiffStatus.Complete, DefaultDiff(toSha)));
        }
    }

    private sealed class ScriptedSource
    {
        private readonly object _gate = new();
        private readonly Dictionary<PathHistoryQuery, Queue<Script>> _scripts = new();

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
                if (!_scripts.TryGetValue(query, out var queue) || queue.Count == 0)
                {
                    script = new Script();
                }
                else
                {
                    script = queue.Dequeue();
                }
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
