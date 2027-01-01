using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserHistoryGitTests
{
    [Fact]
    public async Task History_IsLazy_AndLoadsOnlyOnFirstHistoryEntry()
    {
        using var repo = new TempRepo();
        CommitFile(repo, "a.txt", "one\n", "One");
        CommitFile(repo, "a.txt", "two\n", "Two");
        var deps = new TestDependencies();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host);

        Assert.Null(vm.History);
        SelectRow(vm, "a.txt");
        Assert.Null(vm.History);

        vm.DetailMode = BrowserDetailMode.History;

        Assert.NotNull(vm.History);
        Assert.True(vm.IsHistoryMode);
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        Assert.Equal("History: a.txt (file)", history.Header);
        Assert.Equal(2, history.Entries.Count);
        Assert.Equal("2 commits", history.Summary);
        Assert.Equal("Two", history.Entries[0].Subject);
    }

    [Fact]
    public async Task History_WithoutDependencies_StaysNull_InHistoryMode()
    {
        using var repo = new TempRepo();
        CommitFile(repo, "a.txt", "one\n", "One");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var host = new Host();
        using var vm = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", "main");
        await vm.InitializeAsync();
        SelectRow(vm, "a.txt");

        vm.DetailMode = BrowserDetailMode.History;

        Assert.True(vm.IsHistoryMode);
        Assert.Null(vm.History);
    }

    [Fact]
    public async Task History_NewNodeInHistory_OpensNewQuery_AndContentsNodeChangeResetsWithoutLog()
    {
        using var repo = new TempRepo();
        CommitFile(repo, "a.txt", "a1\n", "A1");
        CommitFile(repo, "b.txt", "b1\n", "B1");
        CommitFile(repo, "a.txt", "a2\n", "A2");
        CommitFile(repo, "c.txt", "c1\n", "C1");
        var deps = new TestDependencies();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host);
        SelectRow(vm, "a.txt");
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        Assert.Equal("a.txt", history.Entries[0].Path);
        Assert.Equal(2, history.Entries.Count);

        SelectRow(vm, "b.txt");
        await deps.Ui.WaitForObservedAsync();
        Assert.Same(history, vm.History);
        Assert.Equal("History: b.txt (file)", history.Header);
        Assert.Equal("b.txt", Assert.Single(history.Entries).Path);

        vm.DetailMode = BrowserDetailMode.Contents;
        Assert.True(history.IsSuspended);

        SelectRow(vm, "c.txt");
        await deps.Ui.WaitForObservedAsync();
        Assert.Empty(history.Entries);
        Assert.Empty(history.SelectedEntries);
        Assert.False(history.IsLoading);

        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        Assert.Equal("History: c.txt (file)", history.Header);
        Assert.Equal("c.txt", Assert.Single(history.Entries).Path);
    }

    [Fact]
    public async Task History_BlameFileChange_ResetsHistory_AndFolderReturnsToContents()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a1\n");
        repo.WriteFile("b.txt", "b1\n");
        repo.WriteFile("dir/inner.txt", "inner\n");
        repo.Commit("Base");
        repo.WriteFile("a.txt", "a2\n");
        repo.Commit("Edit a");
        repo.WriteFile("b.txt", "b2\n");
        repo.Commit("Edit b");
        var deps = new TestDependencies();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host);
        SelectRow(vm, "a.txt");
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        Assert.NotEmpty(history.Entries);

        vm.DetailMode = BrowserDetailMode.Blame;
        await WaitUntilAsync(() => vm.Blame is { State: BlameState.Ready });
        Assert.NotNull(vm.Blame);
        Assert.Same(history, vm.History);

        SelectRow(vm, "b.txt");
        await WaitUntilAsync(() => vm.Blame is { State: BlameState.Ready } && vm.Blame.Path == "b.txt");
        Assert.Equal(BrowserDetailMode.Blame, vm.DetailMode);
        Assert.Empty(history.Entries);
        Assert.Empty(history.SelectedEntries);

        SelectRow(vm, "dir");
        await deps.Ui.WaitForObservedAsync();
        Assert.Equal(BrowserDetailMode.Contents, vm.DetailMode);
        Assert.Null(vm.Blame);
        Assert.True(vm.IsContentsFolder);
        Assert.Empty(history.Entries);
    }

    [Fact]
    public async Task History_RefreshSameNamedRef_RestoresTwoSelectedShas_AndReportsMissing()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var c3 = CommitFile(repo, "a.txt", "three\n", "Three");
        var deps = new TestDependencies();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host);
        SelectRow(vm, "a.txt");
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0], history.Entries[2]]);
        Assert.Equal([c3, c1], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.StartsWith("Compare a.txt (file): ", history.DiffHeader);

        var c4 = CommitFile(repo, "a.txt", "four\n", "Four");
        await vm.RefreshAsync();
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(4, history.Entries.Count);
        Assert.Equal([c3, c1], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.StartsWith("Compare a.txt (file): ", history.DiffHeader);
        Assert.Null(history.SelectionNotice);

        repo.Run("reset", "--hard", c1);
        await vm.RefreshAsync();
        await deps.Ui.WaitForObservedAsync();

        Assert.Single(history.Entries);
        Assert.Equal("Some selected commits are no longer in this history.", history.SelectionNotice);
        Assert.Equal([c1], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.StartsWith("Changes in a.txt (file): ", history.DiffHeader);
    }

    [Fact]
    public async Task History_DifferentNamedRefOnSameSha_IsContextChange_NotRestore()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        CommitFile(repo, "a.txt", "three\n", "Three");
        repo.Run("branch", "alias");
        var deps = new TestDependencies();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host);
        SelectRow(vm, "a.txt");
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0], history.Entries[2]]);
        Assert.Equal(2, history.SelectedEntries.Count);

        await vm.SelectReferenceAsync(BrowserReference.Named("refs/heads/alias"));
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal("refs/heads/alias", vm.Reference);
        Assert.Same(history, vm.History);
        Assert.Equal(3, history.Entries.Count);
        Assert.Single(history.SelectedEntries);
        Assert.Equal("refs/heads/alias", vm.Reference);
        Assert.NotNull(c1);
        Assert.NotNull(c2);
    }

    [Fact]
    public async Task History_HiddenRefresh_DefersLog_AndRestoresOnEntry()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var c3 = CommitFile(repo, "a.txt", "three\n", "Three");
        var deps = new TestDependencies();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host);
        SelectRow(vm, "a.txt");
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0], history.Entries[2]]);
        vm.DetailMode = BrowserDetailMode.Contents;
        Assert.True(history.IsSuspended);
        var entriesBefore = history.Entries.Count;

        var c4 = CommitFile(repo, "a.txt", "four\n", "Four");
        await vm.RefreshAsync();
        Assert.True(history.IsSuspended);
        Assert.False(history.IsLoading);
        Assert.Equal(entriesBefore, history.Entries.Count);

        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(4, history.Entries.Count);
        Assert.Equal([c3, c1], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.StartsWith("Compare a.txt (file): ", history.DiffHeader);
        Assert.Equal("4 commits", history.Summary);
        Assert.NotNull(c2);
        Assert.NotNull(c4);
    }

    [Fact]
    public async Task History_SuspendIncomplete_RestartsCleanWithRestore_AndCompleteReusesWithoutLog()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read);
        SelectRow(vm, "a.txt");
        var firstScript = source.AddScript();
        firstScript.Emit(HistoryCommit(c2, "Two"));
        vm.DetailMode = BrowserDetailMode.History;
        await WaitUntilAsync(() => vm.History is { Entries.Count: 1, SelectedEntries.Count: 1 } history && !history.HasReachedEnd);
        var history = vm.History!;
        Assert.Single(history.Entries);
        Assert.Equal([c2], history.SelectedEntries.Select(entry => entry.Sha));

        vm.DetailMode = BrowserDetailMode.Contents;
        Assert.True(history.IsSuspended);
        Assert.False(history.IsLoading);
        Assert.False(history.HasReachedEnd);
        Assert.Single(history.Entries);

        var secondScript = source.AddScript();
        secondScript.Emit(HistoryCommit(c1, "One"));
        secondScript.Emit(HistoryCommit(c2, "Two"));
        secondScript.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(2, history.Entries.Count);
        Assert.Equal(2, source.Calls);
        Assert.Equal([c2], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.True(history.HasReachedEnd);
        Assert.False(history.IsLoading);
        Assert.Equal("2 commits", history.Summary);

        vm.DetailMode = BrowserDetailMode.Contents;
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        Assert.Equal(2, source.Calls);
        Assert.Equal(2, history.Entries.Count);
        Assert.Equal([c2], history.SelectedEntries.Select(entry => entry.Sha));
    }

    [Fact]
    public async Task History_ModeAndFontChange_DoNotReloadLogOrDiff()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var deps = new TestDependencies();
        var source = new ControlledHistorySource();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read);
        SelectRow(vm, "a.txt");
        var script = source.AddScript();
        script.Emit(HistoryCommit(c1, "One"));
        script.Emit(HistoryCommit(c2, "Two"));
        script.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0]]);
        await deps.Ui.WaitForObservedAsync();
        var calls = source.Calls;
        var entries = history.Entries.ToArray();
        var header = history.DiffHeader;
        var lines = history.DiffLines;
        Assert.NotNull(lines);

        deps.Diff.Mode = DiffViewMode.SideBySide;
        deps.Diff.Font = new FontSelection("Arial", 16, FontSelection.ParseWeight("Normal"));
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(calls, source.Calls);
        Assert.Equal(entries, history.Entries.ToArray());
        Assert.Equal(header, history.DiffHeader);
        Assert.Same(lines, history.DiffLines);
        Assert.Equal(DiffViewMode.SideBySide, deps.Diff.Mode);
        Assert.Equal(16, deps.Diff.Font.Size);
    }

    [Fact]
    public async Task History_WhitespaceChange_ReloadsOnlyDiff_NotLog()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read);
        SelectRow(vm, "a.txt");
        var script = source.AddScript();
        script.Emit(HistoryCommit(c2, "Two"));
        script.Emit(HistoryCommit(c1, "One"));
        script.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0]]);
        var entries = history.Entries.ToArray();
        var selected = history.SelectedEntries;
        var calls = source.Calls;

        deps.Diff.IgnoreWhitespaceChanges = true;
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(calls, source.Calls);
        Assert.Equal(entries, history.Entries.ToArray());
        Assert.Equal(selected, history.SelectedEntries);
        Assert.Same(entries[0], history.Entries[0]);
    }

    [Fact]
    public async Task History_FailedOtherRefSwitch_ClearsHistory_ButKeepsPublication_ThenRefreshLoadsIt()
    {
        using var repo = new TempRepo();
        CommitFile(repo, "a.txt", "one\n", "One");
        CommitFile(repo, "a.txt", "two\n", "Two");
        var deps = new TestDependencies();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host);
        SelectRow(vm, "a.txt");
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0]]);
        Assert.NotEmpty(history.Entries);
        var sha = vm.CommitSha;

        await vm.SelectReferenceAsync(BrowserReference.Named("refs/heads/missing"));

        Assert.Equal("refs/heads/main", vm.Reference);
        Assert.Equal(sha, vm.CommitSha);
        Assert.True(vm.HasBanner);
        Assert.Empty(history.Entries);
        Assert.Empty(history.SelectedEntries);
        Assert.Null(history.DiffLines);
        Assert.False(history.IsLoading);
        Assert.Equal("History", history.Header);
        Assert.Equal(string.Empty, history.Summary);

        await vm.RefreshAsync();
        await deps.Ui.WaitForObservedAsync();
        Assert.Equal(2, history.Entries.Count);
        Assert.NotEmpty(history.SelectedEntries);
        Assert.False(history.IsLoading);
    }

    [Fact]
    public async Task History_UnavailableRef_ClearsHeaderAndSummary()
    {
        using var repo = new TempRepo();
        CommitFile(repo, "a.txt", "one\n", "One");
        repo.Run("branch", "temp");
        var deps = new TestDependencies();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host, reference: "temp");
        SelectRow(vm, "a.txt");
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        Assert.Equal("History: a.txt (file)", history.Header);
        Assert.Equal("1 commit", history.Summary);

        repo.Run("branch", "-D", "temp");
        await vm.RefreshAsync();
        await deps.Ui.WaitForObservedAsync();

        Assert.False(vm.IsAvailable);
        Assert.Contains("was not found", vm.Banner);
        Assert.Equal("History", history.Header);
        Assert.Equal(string.Empty, history.Summary);
        Assert.Empty(history.Entries);
        Assert.Empty(history.SelectedEntries);
    }

    [Fact]
    public async Task History_EmptyMessage_ForFileFolderAndRoot()
    {
        using var repo = new TempRepo();
        CommitFile(repo, "a.txt", "one\n", "One");
        CommitFile(repo, "dir/b.txt", "two\n", "Two");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read);

        SelectRow(vm, "a.txt");
        var fileScript = source.AddScript();
        fileScript.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await WaitUntilAsync(() => vm.History is { HasReachedEnd: true, IsLoading: false } && !vm.HasHistoryFolderNotice);
        Assert.Equal("No commits changed this file on main.", vm.HistoryEmptyMessage);
        Assert.True(vm.HasHistoryEmptyMessage);

        vm.DetailMode = BrowserDetailMode.Contents;
        SelectRow(vm, "dir");
        var folderScript = source.AddScript();
        folderScript.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await WaitUntilAsync(() => vm.History is { HasReachedEnd: true, IsLoading: false } && vm.HistoryFolderNotice.Length > 0);
        Assert.Equal("No commits changed this folder on main.", vm.HistoryEmptyMessage);
        Assert.True(vm.HasHistoryEmptyMessage);

        vm.DetailMode = BrowserDetailMode.Contents;
        vm.SelectRoot();
        var rootScript = source.AddScript();
        rootScript.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await WaitUntilAsync(() => vm.History is { HasReachedEnd: true, IsLoading: false } && !vm.HasHistoryFolderNotice);
        Assert.Equal("No commits in this repository.", vm.HistoryEmptyMessage);
        Assert.True(vm.HasHistoryEmptyMessage);
    }

    [Fact]
    public async Task History_DisposeDuringLoad_ReleasesModel_AndRepeatedDisposeIsSafe()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read);
        SelectRow(vm, "a.txt");
        var script = source.AddScript();
        script.Emit(HistoryCommit(c1, "One"));
        vm.DetailMode = BrowserDetailMode.History;
        await WaitUntilAsync(() => vm.History is { Entries.Count: 1, SelectedEntries.Count: 1 } history && history.IsLoading);
        var history = vm.History!;
        Assert.True(history.IsLoading);

        vm.Dispose();
        vm.Dispose();

        Assert.Null(vm.History);
        Assert.Empty(history.Entries);
        script.Complete();
        await Task.Yield();
    }

    [Fact]
    public async Task History_CancelledRefreshWhileHidden_DefersIncompleteReloadUntilEntry()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var gate = new ResolveGate();
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read, gate);
        SelectRow(vm, "a.txt");
        var firstScript = source.AddScript();
        firstScript.Emit(HistoryCommit(c2, "Two"));
        vm.DetailMode = BrowserDetailMode.History;
        await WaitUntilAsync(() => vm.History is { Entries.Count: 1, SelectedEntries.Count: 1 } history && !history.HasReachedEnd);
        var history = vm.History!;
        Assert.False(history.HasReachedEnd);

        vm.DetailMode = BrowserDetailMode.Contents;
        Assert.True(history.IsSuspended);
        gate.Arm();
        var refresh = vm.RefreshAsync();
        await gate.Started;
        var secondScript = source.AddScript();
        secondScript.Emit(HistoryCommit(c1, "One"));
        secondScript.Emit(HistoryCommit(c2, "Two"));
        secondScript.Complete();

        Assert.False(await vm.SelectInputAsync(string.Empty));
        await refresh.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(1, source.Calls);
        Assert.True(history.IsSuspended);
        Assert.Single(history.Entries);
        Assert.False(history.IsLoading);

        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        Assert.Equal(2, source.Calls);
        Assert.False(history.IsSuspended);
        Assert.Equal(2, history.Entries.Count);
        Assert.Equal([c2], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.True(history.HasReachedEnd);
        Assert.False(history.IsLoading);
    }

    [Fact]
    public async Task History_CancelledRefreshWhileHidden_KeepsCompletedHistorySuspendedUntilEntry()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var gate = new ResolveGate();
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read, gate);
        SelectRow(vm, "a.txt");
        var script = source.AddScript();
        script.Emit(HistoryCommit(c2, "Two"));
        script.Emit(HistoryCommit(c1, "One"));
        script.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0]]);
        Assert.NotNull(history.DiffLines);
        Assert.True(history.HasReachedEnd);
        vm.DetailMode = BrowserDetailMode.Contents;
        Assert.True(history.IsSuspended);

        gate.Arm();
        var refresh = vm.RefreshAsync();
        await gate.Started;
        Assert.False(await vm.SelectInputAsync(string.Empty));
        await refresh.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await deps.Ui.WaitForObservedAsync();

        Assert.True(history.IsSuspended);
        Assert.Equal(1, source.Calls);
        Assert.Equal(2, history.Entries.Count);
        Assert.NotNull(history.DiffLines);

        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        Assert.False(history.IsSuspended);
        Assert.Equal(1, source.Calls);
        Assert.Equal([c2], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.NotNull(history.DiffLines);
    }

    [Fact]
    public async Task History_CancelledRefreshAfterNodeChange_VisibleHistoryLoadsCurrentNodeFresh()
    {
        using var repo = new TempRepo();
        var a1 = CommitFile(repo, "a.txt", "a1\n", "A1");
        var a2 = CommitFile(repo, "a.txt", "a2\n", "A2");
        var b1 = CommitFile(repo, "b.txt", "b1\n", "B1");
        var b2 = CommitFile(repo, "b.txt", "b2\n", "B2");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var gate = new ResolveGate();
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read, gate);
        SelectRow(vm, "a.txt");
        var firstScript = source.AddScript();
        firstScript.Emit(HistoryCommit(a2, "A2"));
        firstScript.Emit(HistoryCommit(a1, "A1"));
        firstScript.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);
        Assert.Equal(2, history.SelectedEntries.Count);

        gate.Arm();
        var refresh = vm.RefreshAsync();
        await gate.Started;
        SelectRow(vm, "b.txt");
        Assert.Empty(history.Entries);
        var secondScript = source.AddScript();
        secondScript.Emit(HistoryCommit(b2, "B2", "b.txt"));
        secondScript.Emit(HistoryCommit(b1, "B1", "b.txt"));
        secondScript.Complete();

        Assert.False(await vm.SelectInputAsync(string.Empty));
        await refresh.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(2, source.Calls);
        Assert.False(history.IsSuspended);
        Assert.Equal("History: b.txt (file)", history.Header);
        Assert.Equal(2, history.Entries.Count);
        Assert.All(history.Entries, entry => Assert.Equal("b.txt", entry.Path));
        var selected = Assert.Single(history.SelectedEntries);
        Assert.Equal(b2, selected.Sha);
    }

    [Fact]
    public async Task History_CancelledRefreshAfterNodeChange_HiddenWaitsForEntry()
    {
        using var repo = new TempRepo();
        var a1 = CommitFile(repo, "a.txt", "a1\n", "A1");
        var a2 = CommitFile(repo, "a.txt", "a2\n", "A2");
        var b1 = CommitFile(repo, "b.txt", "b1\n", "B1");
        var b2 = CommitFile(repo, "b.txt", "b2\n", "B2");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var gate = new ResolveGate();
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read, gate);
        SelectRow(vm, "a.txt");
        var firstScript = source.AddScript();
        firstScript.Emit(HistoryCommit(a2, "A2"));
        firstScript.Emit(HistoryCommit(a1, "A1"));
        firstScript.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        Assert.Equal(2, history.Entries.Count);
        vm.DetailMode = BrowserDetailMode.Contents;
        Assert.True(history.IsSuspended);

        gate.Arm();
        var refresh = vm.RefreshAsync();
        await gate.Started;
        SelectRow(vm, "b.txt");
        Assert.Empty(history.Entries);
        var secondScript = source.AddScript();
        secondScript.Emit(HistoryCommit(b2, "B2", "b.txt"));
        secondScript.Emit(HistoryCommit(b1, "B1", "b.txt"));
        secondScript.Complete();

        Assert.False(await vm.SelectInputAsync(string.Empty));
        await refresh.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(1, source.Calls);
        Assert.Empty(history.Entries);
        Assert.False(history.IsLoading);

        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        Assert.Equal(2, source.Calls);
        Assert.False(history.IsSuspended);
        Assert.Equal("History: b.txt (file)", history.Header);
        Assert.Equal(2, history.Entries.Count);
        Assert.All(history.Entries, entry => Assert.Equal("b.txt", entry.Path));
        Assert.Equal(b2, Assert.Single(history.SelectedEntries).Sha);
    }

    [Fact]
    public async Task History_DeferredRefreshDuringPublish_KeepsSelectedShas()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var c3 = CommitFile(repo, "a.txt", "three\n", "Three");
        var deps = new TestDependencies();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host);
        SelectRow(vm, "a.txt");
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0], history.Entries[2]]);
        Assert.Equal([c3, c1], history.SelectedEntries.Select(entry => entry.Sha));

        CommitFile(repo, "a.txt", "four\n", "Four");
        Task? deferred = null;
        NotifyCollectionChangedEventHandler? handler = null;
        handler = (_, _) =>
        {
            if (deferred is not null)
            {
                return;
            }

            vm.Rows.CollectionChanged -= handler;
            deferred = vm.RefreshAsync();
            Assert.False(deferred.IsCompleted);
        };
        vm.Rows.CollectionChanged += handler;

        await vm.RefreshAsync();
        Assert.NotNull(deferred);
        await deferred.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(4, history.Entries.Count);
        Assert.Equal([c3, c1], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.StartsWith("Compare a.txt (file): ", history.DiffHeader);
        Assert.Equal("4 commits", history.Summary);
        Assert.Null(history.SelectionNotice);
        Assert.NotNull(c2);
    }

    [Fact]
    public async Task History_NodeChangeDuringRefresh_ClearsHistory_AndInvalidatesRestore()
    {
        using var repo = new TempRepo();
        CommitFile(repo, "a.txt", "a1\n", "A1");
        CommitFile(repo, "a.txt", "a2\n", "A2");
        CommitFile(repo, "b.txt", "b1\n", "B1");
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var gate = new ResolveGate();
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, resolveGate: gate);
        SelectRow(vm, "a.txt");
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);
        Assert.Equal(2, history.SelectedEntries.Count);

        gate.Arm();
        var refresh = vm.RefreshAsync();
        await gate.Started;

        SelectRow(vm, "b.txt");
        Assert.Empty(history.Entries);
        Assert.Empty(history.SelectedEntries);
        Assert.Null(history.DiffLines);
        SelectRow(vm, "a.txt");
        Assert.Empty(history.Entries);
        Assert.Empty(history.SelectedEntries);

        gate.Release();
        await refresh.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await deps.Ui.WaitForObservedAsync();
        Assert.Equal("History: a.txt (file)", history.Header);
        Assert.Equal(2, history.Entries.Count);
        Assert.Single(history.SelectedEntries);
        Assert.Equal(history.Entries[0].Sha, history.SelectedEntries[0].Sha);

        gate.Arm();
        var refreshB = vm.RefreshAsync();
        await gate.Started;
        SelectRow(vm, "b.txt");
        gate.Release();
        await refreshB.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await deps.Ui.WaitForObservedAsync();
        Assert.Equal("History: b.txt (file)", history.Header);
        Assert.Equal("b.txt", Assert.Single(history.Entries).Path);
        Assert.Single(history.SelectedEntries);
    }

    [Fact]
    public async Task History_CancelledRefreshByInvalidInput_ResumesCompletedHistory()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var gate = new ResolveGate();
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read, gate);
        SelectRow(vm, "a.txt");
        var script = source.AddScript();
        script.Emit(HistoryCommit(c2, "Two"));
        script.Emit(HistoryCommit(c1, "One"));
        script.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0]]);
        Assert.NotNull(history.DiffLines);
        Assert.Equal(1, source.Calls);

        gate.Arm();
        var refresh = vm.RefreshAsync();
        await gate.Started;
        Assert.True(history.IsSuspended);

        Assert.False(await vm.SelectInputAsync(string.Empty));
        await refresh.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await deps.Ui.WaitForObservedAsync();

        Assert.False(history.IsSuspended);
        Assert.Equal(1, source.Calls);
        Assert.Equal(2, history.Entries.Count);
        Assert.Equal([c2], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.NotNull(history.DiffLines);
        await history.SetSelectionAsync([history.Entries[1]]);
        Assert.NotNull(history.DiffLines);
        Assert.StartsWith($"Changes in a.txt (file): {history.Entries[1].ShortSha} ", history.DiffHeader);
    }

    [Fact]
    public async Task History_CancelledRefreshByInvalidInput_ReloadsIncompleteHistoryWithRestore()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var gate = new ResolveGate();
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read, gate);
        SelectRow(vm, "a.txt");
        var firstScript = source.AddScript();
        firstScript.Emit(HistoryCommit(c2, "Two"));
        vm.DetailMode = BrowserDetailMode.History;
        await WaitUntilAsync(() => vm.History is { Entries.Count: 1, SelectedEntries.Count: 1 } history && !history.HasReachedEnd);

        gate.Arm();
        var refresh = vm.RefreshAsync();
        await gate.Started;
        Assert.True(vm.History!.IsSuspended);
        var secondScript = source.AddScript();
        secondScript.Emit(HistoryCommit(c1, "One"));
        secondScript.Emit(HistoryCommit(c2, "Two"));
        secondScript.Complete();

        Assert.False(await vm.SelectInputAsync(string.Empty));
        await refresh.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await deps.Ui.WaitForObservedAsync();

        var history = vm.History!;
        Assert.False(history.IsSuspended);
        Assert.Equal(2, source.Calls);
        Assert.Equal(2, history.Entries.Count);
        Assert.Equal([c2], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.True(history.HasReachedEnd);
        Assert.False(history.IsLoading);
        Assert.Null(history.SelectionNotice);
    }

    [Fact]
    public async Task History_FirstParent_AppliesToRootFolderAndFileQueries()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "dir/a.txt", "one\n", "One");
        var deps = new TestDependencies { HistoryFirstParent = true };
        var source = new ControlledHistorySource();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read);
        Assert.True(vm.HistoryFirstParent);

        var rootScript = source.AddScript();
        rootScript.Emit(HistoryCommit(c1, "One", path: string.Empty));
        rootScript.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var rootQuery = Assert.Single(source.Queries);
        Assert.Equal((string.Empty, true, true), (rootQuery.Path, rootQuery.IsFolder, rootQuery.FirstParent));

        vm.DetailMode = BrowserDetailMode.Contents;
        var folderScript = source.AddScript();
        folderScript.Emit(HistoryCommit(c1, "One", path: "dir"));
        folderScript.Complete();
        SelectRow(vm, "dir");
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var folderQuery = source.Queries[1];
        Assert.Equal(("dir", true, true), (folderQuery.Path, folderQuery.IsFolder, folderQuery.FirstParent));

        vm.DetailMode = BrowserDetailMode.Contents;
        var fileScript = source.AddScript();
        fileScript.Emit(HistoryCommit(c1, "One", path: "dir/a.txt"));
        fileScript.Complete();
        await vm.SelectPathAsync("dir/a.txt");
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var fileQuery = source.Queries[2];
        Assert.Equal(("dir/a.txt", false, true), (fileQuery.Path, fileQuery.IsFolder, fileQuery.FirstParent));
        Assert.Equal(3, source.Calls);
    }

    [Fact]
    public async Task History_FirstParentChange_WhileVisible_ResetsSelectionAndReloadsFresh()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var c3 = CommitFile(repo, "a.txt", "three\n", "Three");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read);
        SelectRow(vm, "a.txt");
        var firstScript = source.AddScript();
        firstScript.Emit(HistoryCommit(c2, "Two"));
        firstScript.Emit(HistoryCommit(c1, "One"));
        firstScript.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);
        Assert.Equal(2, history.SelectedEntries.Count);
        Assert.NotNull(history.DiffLines);

        var secondScript = source.AddScript();
        secondScript.Emit(HistoryCommit(c3, "Three"));
        secondScript.Complete();
        vm.HistoryFirstParent = true;
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(2, source.Calls);
        var changedQuery = source.Queries[1];
        Assert.True(changedQuery.FirstParent);
        Assert.Equal("a.txt", changedQuery.Path);
        Assert.Single(history.Entries);
        Assert.Equal([c3], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.Null(history.SelectionNotice);

        var thirdScript = source.AddScript();
        thirdScript.Emit(HistoryCommit(c3, "Three"));
        thirdScript.Emit(HistoryCommit(c1, "One"));
        thirdScript.Complete();
        await vm.RefreshAsync();
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(3, source.Calls);
        Assert.True(source.Queries[2].FirstParent);
        Assert.Equal(2, history.Entries.Count);
        Assert.Single(history.SelectedEntries);
        Assert.Equal(c3, history.SelectedEntries[0].Sha);
    }

    [Fact]
    public async Task History_FirstParentChange_WhileHidden_DoesNotLoadUntilHistoryEntry()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read);
        SelectRow(vm, "a.txt");
        var firstScript = source.AddScript();
        firstScript.Emit(HistoryCommit(c2, "Two"));
        firstScript.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0]]);
        Assert.NotEmpty(history.SelectedEntries);

        vm.DetailMode = BrowserDetailMode.Contents;
        Assert.True(history.IsSuspended);
        vm.HistoryFirstParent = true;
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(1, source.Calls);
        Assert.Empty(history.Entries);
        Assert.Empty(history.SelectedEntries);
        Assert.Null(history.DiffLines);

        var secondScript = source.AddScript();
        secondScript.Emit(HistoryCommit(c2, "Two"));
        secondScript.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(2, source.Calls);
        Assert.True(source.Queries[1].FirstParent);
        Assert.Single(history.Entries);
        Assert.Equal([c2], history.SelectedEntries.Select(entry => entry.Sha));
    }

    [Fact]
    public async Task History_FirstParentChange_DuringSlowRefresh_InvalidatesRestoreAndLoadsFresh()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var c2 = CommitFile(repo, "a.txt", "two\n", "Two");
        var source = new ControlledHistorySource();
        var deps = new TestDependencies();
        using var host = new Host();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var gate = new ResolveGate();
        using var vm = await OpenBrowserInternalAsync(repo, session, deps, host, source.Read, gate);
        SelectRow(vm, "a.txt");
        var firstScript = source.AddScript();
        firstScript.Emit(HistoryCommit(c2, "Two"));
        firstScript.Emit(HistoryCommit(c1, "One"));
        firstScript.Complete();
        vm.DetailMode = BrowserDetailMode.History;
        await deps.Ui.WaitForObservedAsync();
        var history = vm.History!;
        await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);
        Assert.Equal(2, history.SelectedEntries.Count);

        gate.Arm();
        var refresh = vm.RefreshAsync();
        await gate.Started;
        Assert.True(history.IsSuspended);

        vm.HistoryFirstParent = true;
        await deps.Ui.WaitForObservedAsync();
        Assert.Equal(1, source.Calls);
        Assert.Empty(history.Entries);
        Assert.Empty(history.SelectedEntries);
        Assert.Null(history.DiffLines);

        var secondScript = source.AddScript();
        secondScript.Emit(HistoryCommit(c2, "Two"));
        secondScript.Emit(HistoryCommit(c1, "One"));
        secondScript.Complete();
        gate.Release();
        await refresh.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await deps.Ui.WaitForObservedAsync();

        Assert.Equal(2, source.Calls);
        Assert.True(source.Queries[1].FirstParent);
        Assert.Equal(2, history.Entries.Count);
        Assert.Equal([c2], history.SelectedEntries.Select(entry => entry.Sha));
        Assert.False(history.IsSuspended);
    }

    [Fact]
    public async Task History_FirstParent_SaveCallbackAndPerWindowValues()
    {
        using var repo = new TempRepo();
        var c1 = CommitFile(repo, "a.txt", "one\n", "One");
        var deps = new TestDependencies();
        using var host1 = new Host();
        using var host2 = new Host();
        using var vm1 = await OpenBrowserAsync(repo, deps, host1);
        using var vm2 = await OpenBrowserAsync(repo, deps, host2);
        Assert.False(vm1.HistoryFirstParent);
        Assert.False(vm2.HistoryFirstParent);

        vm1.HistoryFirstParent = true;
        Assert.True(vm1.HistoryFirstParent);
        Assert.False(vm2.HistoryFirstParent);
        Assert.True(deps.HistoryFirstParent);
        Assert.Equal(1, deps.SaveCalls);

        vm1.HistoryFirstParent = true;
        Assert.Equal(1, deps.SaveCalls);

        using var host3 = new Host();
        using var vm3 = await OpenBrowserAsync(repo, deps, host3);
        Assert.True(vm3.HistoryFirstParent);
        Assert.False(vm2.HistoryFirstParent);
        Assert.NotNull(c1);
    }

    [Fact]
    public async Task History_FirstParent_WithoutDependencies_ChangesValueWithoutHistory()
    {
        using var repo = new TempRepo();
        CommitFile(repo, "a.txt", "one\n", "One");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var host = new Host();
        using var vm = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", "main");
        await vm.InitializeAsync();
        vm.DetailMode = BrowserDetailMode.History;
        Assert.Null(vm.History);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.HistoryFirstParent = true;
        await vm.RefreshAsync();
        vm.HistoryFirstParent = false;

        Assert.False(vm.HistoryFirstParent);
        Assert.Null(vm.History);
        Assert.Equal(2, changed.Count(name => name == nameof(RepoBrowserViewModel.HistoryFirstParent)));
    }

    private static string CommitFile(TempRepo repo, string path, string content, string message)
    {
        repo.WriteFile(path, content);
        repo.Commit(message);
        return repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
    }

    private static void SelectRow(RepoBrowserViewModel vm, string path)
    {
        vm.SelectedRow = vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == path);
    }

    private static FileHistoryCommit HistoryCommit(string sha, string subject, string path = "a.txt") =>
        new(
            new Commit(sha, [], "Author", "author@example.com", DateTimeOffset.UnixEpoch, subject),
            path);

    private static async Task<RepoBrowserViewModel> OpenBrowserAsync(
        TempRepo repo,
        TestDependencies deps,
        Host host,
        string reference = "main")
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var vm = new RepoBrowserViewModel(
            session,
            new RepoTreeCache(),
            host,
            "repo",
            reference,
            dependencies: deps.Create());
        await vm.InitializeAsync();
        return vm;
    }

    private static async Task<RepoBrowserViewModel> OpenBrowserInternalAsync(
        TempRepo repo,
        RepoSession session,
        TestDependencies deps,
        Host host,
        Func<PathHistoryQuery, CancellationToken, IAsyncEnumerable<FileHistoryCommit>>? historySource = null,
        ResolveGate? resolveGate = null)
    {
        var ops = new RepoTreeOps(repo.Runner);
        var vm = new RepoBrowserViewModel(
            session,
            new RepoTreeCache(),
            host,
            "repo",
            BrowserReference.FromInitialReference("main"),
            _ => true,
            (value, token) => resolveGate is null
                ? ops.ResolveCommitAsync(session.RepoPath, value, token)
                : resolveGate.Resolve(token => ops.ResolveCommitAsync(session.RepoPath, value, token), token),
            (treeish, token) => ops.ListAsync(session.RepoPath, treeish, token),
            dependencies: deps.Create(),
            historySource: historySource);
        await vm.InitializeAsync();
        return vm;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.True(condition(), "The condition was not true before the timeout.");
    }

    private sealed class TestDependencies
    {
        private SyntaxService? _syntax;

        public InlineUiDispatcher Ui { get; } = new();

        public SyntaxService Syntax => _syntax ??= new SyntaxService(Ui, HighlightFixture.CreateLoader(_ => { }), _ => { });

        public DiffDisplayViewModel Diff { get; } = new();

        public bool HistoryFirstParent { get; set; }

        public int SaveCalls { get; private set; }

        public RepoBrowserDependencies Create() => new(
            Ui,
            Syntax,
            Diff,
            HistoryFirstParent: HistoryFirstParent,
            SaveHistoryFirstParent: value =>
            {
                HistoryFirstParent = value;
                SaveCalls++;
            });
    }

    private sealed class Host : IRepoBrowserHost, IDisposable
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public void RaiseRefsChanged() => RefsChanged?.Invoke();

        public void Dispose()
        {
            // The browser unsubscribes in Dispose; the host only keeps the events for the test.
            _ = RefsChanged;
            _ = Closed;
        }
    }

    private sealed class ResolveGate
    {
        private readonly object _gate = new();
        private TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _armed;

        public Task Started => _started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        public void Arm()
        {
            lock (_gate)
            {
                _started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _armed = true;
            }
        }

        public void Release()
        {
            TaskCompletionSource release;
            lock (_gate)
            {
                release = _release;
            }

            release.TrySetResult();
        }

        public async Task<string> Resolve(Func<CancellationToken, Task<string>> next, CancellationToken token)
        {
            Task? wait = null;
            lock (_gate)
            {
                if (_armed)
                {
                    _armed = false;
                    _started.TrySetResult();
                    wait = _release.Task;
                }
            }

            if (wait is not null)
            {
                await wait.WaitAsync(token).ConfigureAwait(false);
            }

            return await next(token).ConfigureAwait(false);
        }
    }

    private sealed class ControlledHistorySource
    {
        private readonly object _gate = new();
        private readonly Queue<Script> _scripts = new();
        private readonly List<PathHistoryQuery> _queries = [];

        public int Calls { get; private set; }

        public PathHistoryQuery[] Queries
        {
            get
            {
                lock (_gate)
                {
                    return [.. _queries];
                }
            }
        }

        public Script AddScript()
        {
            var script = new Script();
            lock (_gate)
            {
                _scripts.Enqueue(script);
            }

            return script;
        }

        public IAsyncEnumerable<FileHistoryCommit> Read(PathHistoryQuery query, CancellationToken token)
        {
            Script script;
            lock (_gate)
            {
                Calls++;
                _queries.Add(query);
                if (_scripts.Count == 0)
                {
                    throw new InvalidOperationException("No script queued.");
                }

                script = _scripts.Dequeue();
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
