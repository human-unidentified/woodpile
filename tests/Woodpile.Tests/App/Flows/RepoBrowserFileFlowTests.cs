using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Flows;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserFileFlowTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public Task CommitRequests_PassTheFixedSnapshotPathKindAndMode() => UiThread.Run(async () =>
    {
        var first = Commit("a.txt", "one\n", "First");
        var second = Commit("dir/b.txt", "two\n", "Second");
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        var opened = new List<BrowserOpenRequest>();
        var flow = CreateFlow(opened);

        await flow.OpenAtCommitAsync(tab, first);
        await flow.OpenFileHistoryAtCommitAsync(tab, second, "dir/b.txt");
        await flow.OpenFileHistoryAtCommitAsync(tab, second, "sub", TreeEntryKind.Submodule);

        Assert.Collection(
            opened,
            request =>
            {
                Assert.Equal(first, request.Reference.Value);
                Assert.True(request.Reference.IsSnapshot);
                Assert.Null(request.Path);
                Assert.Null(request.Kind);
                Assert.Equal(BrowserDetailMode.Contents, request.Mode);
            },
            request =>
            {
                Assert.Equal(second, request.Reference.Value);
                Assert.True(request.Reference.IsSnapshot);
                Assert.Equal("dir/b.txt", request.Path);
                Assert.Equal(TreeEntryKind.Blob, request.Kind);
                Assert.Equal(BrowserDetailMode.History, request.Mode);
            },
            request => Assert.Equal(TreeEntryKind.Submodule, request.Kind));
    });

    [Fact]
    public Task WorkingCopyRequest_UsesTheFixedHeadShaSnapshot_AlsoWhenDetached() => UiThread.Run(async () =>
    {
        var head = Commit("a.txt", "one\n", "First");
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        var opened = new List<BrowserOpenRequest>();
        var flow = CreateFlow(opened);

        await flow.OpenFileHistoryFromWorkingCopyAsync(tab, "a.txt");

        var request = Assert.Single(opened);
        Assert.Equal(head, request.Reference.Value);
        Assert.True(request.Reference.IsSnapshot);
        Assert.Equal("a.txt", request.Path);
        Assert.Equal(TreeEntryKind.Blob, request.Kind);
        Assert.Equal(BrowserDetailMode.History, request.Mode);

        opened.Clear();
        _repo.Run("checkout", "--quiet", "--detach", head);
        await flow.OpenFileHistoryFromWorkingCopyAsync(tab, "a.txt");

        request = Assert.Single(opened);
        Assert.Equal(head, request.Reference.Value);
        Assert.True(request.Reference.IsSnapshot);
    });

    [Fact]
    public Task WorkingCopyRequest_CancelledOrClosedTab_OpensNothing() => UiThread.Run(async () =>
    {
        Commit("a.txt", "one\n", "First");
        var tab = await TestTab.OpenAsync(_repo, _ui);
        var opened = new List<BrowserOpenRequest>();
        var flow = CreateFlow(opened);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await flow.OpenFileHistoryFromWorkingCopyAsync(tab, "a.txt", cancellationToken: cancellation.Token);
        tab.Dispose();
        await flow.OpenFileHistoryFromWorkingCopyAsync(tab, "a.txt");
        await flow.OpenAtCommitAsync(tab, new string('a', 40));
        await flow.OpenFileHistoryAtCommitAsync(tab, new string('a', 40), "a.txt");

        Assert.Empty(opened);
    });

    [Fact]
    public Task OverlayRequest_UsesHeadForLegacyQuery_AndFixedShaWhenTheQueryHasOne() => UiThread.Run(async () =>
    {
        var first = Commit("a.txt", "one\n", "First");
        var second = Commit("a.txt", "two\n", "Second");
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        var opened = new List<BrowserOpenRequest>();
        var flow = CreateFlow(opened);

        await tab.FileHistory.OpenAsync("a.txt");
        Assert.Null(tab.FileHistory.FixedCommitSha);
        Assert.Contains("at HEAD", tab.FileHistory.BrowserOpenToolTip, StringComparison.Ordinal);
        await flow.OpenFileHistoryFromOverlayAsync(tab);

        var request = Assert.Single(opened);
        Assert.Equal(second, request.Reference.Value);
        Assert.True(request.Reference.IsSnapshot);
        Assert.Equal("a.txt", request.Path);
        Assert.Equal(TreeEntryKind.Blob, request.Kind);
        Assert.Equal(BrowserDetailMode.History, request.Mode);

        opened.Clear();
        await tab.FileHistory.OpenAsync(new PathHistoryQuery(first, "a.txt", IsFolder: false, Follow: true));
        Assert.Equal(first, tab.FileHistory.FixedCommitSha);
        Assert.Contains($"at commit {first[..7]}", tab.FileHistory.BrowserOpenToolTip, StringComparison.Ordinal);
        await flow.OpenFileHistoryFromOverlayAsync(tab);

        request = Assert.Single(opened);
        Assert.Equal(first, request.Reference.Value);
        Assert.True(request.Reference.IsSnapshot);
        Assert.Equal(BrowserDetailMode.History, request.Mode);
        Assert.NotEqual(second, request.Reference.Value);
    });

    [Fact]
    public Task OpenFromOverlay_OnASubmodule_PassesItsKind() => UiThread.Run(async () =>
    {
        var first = Commit("a.txt", "one\n", "First");
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        var opened = new List<BrowserOpenRequest>();
        var flow = CreateFlow(opened);

        await tab.FileHistory.OpenAsync(new PathHistoryQuery("HEAD", "a.txt", IsFolder: false, IsSubmodule: true));
        await flow.OpenFileHistoryFromOverlayAsync(tab);
        await tab.FileHistory.OpenAsync(new PathHistoryQuery(first, "a.txt", IsFolder: false, IsSubmodule: true));
        await flow.OpenFileHistoryFromOverlayAsync(tab);

        Assert.Equal([TreeEntryKind.Submodule, TreeEntryKind.Submodule], opened.Select(request => request.Kind));
    });

    [Fact]
    public async Task BrowserHistoryEntry_PropagatesCurrentNodePathKindAndHistoryMode()
    {
        var first = Commit("a.txt", "one\n", "First");
        Commit("a.txt", "two\n", "Second");
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var host = new Host();
        var opened = new List<BrowserOpenRequest>();
        using var viewModel = new RepoBrowserViewModel(
            session,
            new RepoTreeCache(),
            host,
            "repo",
            BrowserReference.Named("refs/heads/main"),
            openRequest: request => opened.Add(request));
        await viewModel.InitializeAsync();
        viewModel.SelectedRow = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "a.txt");
        viewModel.DetailMode = BrowserDetailMode.History;
        var entry = new FileHistoryEntry(
            first, first[..7], "First", "Author", "now", DateTimeOffset.UnixEpoch, "a.txt");

        await viewModel.OpenHistoryEntryInNewWindowAsync(entry);

        var request = Assert.Single(opened);
        Assert.Equal(first, request.Reference.Value);
        Assert.True(request.Reference.IsSnapshot);
        Assert.Equal("a.txt", request.Path);
        Assert.Equal(TreeEntryKind.Blob, request.Kind);
        Assert.Equal(BrowserDetailMode.History, request.Mode);

        opened.Clear();
        viewModel.SelectRoot();
        await viewModel.OpenHistoryEntryInNewWindowAsync(entry);

        request = Assert.Single(opened);
        Assert.Equal(string.Empty, request.Path);
        Assert.Equal(TreeEntryKind.Tree, request.Kind);
        Assert.Equal(BrowserDetailMode.History, request.Mode);

        opened.Clear();
        viewModel.Dispose();
        await viewModel.OpenHistoryEntryInNewWindowAsync(entry);
        Assert.Empty(opened);
    }

    [Fact]
    public async Task BrowserHistoryEntry_CapturedRequestKeepsOldPathAfterSelectionChanges()
    {
        var first = Commit("a.txt", "one\n", "First");
        Commit("b.txt", "two\n", "Second");
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var host = new Host();
        var opened = new List<BrowserOpenRequest>();
        using var viewModel = new RepoBrowserViewModel(
            session,
            new RepoTreeCache(),
            host,
            "repo",
            BrowserReference.Named("refs/heads/main"),
            openRequest: request => opened.Add(request));
        await viewModel.InitializeAsync();
        var rows = viewModel.Rows.Cast<RepoTreeRow>().ToArray();
        viewModel.SelectedRow = rows.Single(row => row.Path == "a.txt");
        viewModel.DetailMode = BrowserDetailMode.History;
        var entry = new FileHistoryEntry(
            first, first[..7], "First", "Author", "now", DateTimeOffset.UnixEpoch, "a.txt");

        var request = viewModel.CaptureHistoryEntryRequest(entry);
        Assert.NotNull(request);
        viewModel.SelectedRow = rows.Single(row => row.Path == "b.txt");
        await viewModel.OpenInNewWindowAsync(request!);

        var openedRequest = Assert.Single(opened);
        Assert.Same(request, openedRequest);
        Assert.Equal("a.txt", openedRequest.Path);
        Assert.Equal(TreeEntryKind.Blob, openedRequest.Kind);
        Assert.Equal(BrowserDetailMode.History, openedRequest.Mode);
        Assert.Equal(first, openedRequest.Reference.Value);
    }

    [Fact]
    public async Task NavigateAsync_ReportsExactAndFallbackSelections()
    {
        Commit("a.txt", "one\n", "First");
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var host = new Host();
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", "main");
        await viewModel.InitializeAsync();

        var exact = await viewModel.NavigateAsync(
            "a.txt", TreeEntryKind.Blob, BrowserReference.Named("refs/heads/main"), CancellationToken.None);
        Assert.Equal(BrowserPathSelection.Exact, exact);
        Assert.Equal("a.txt", viewModel.SelectedRow?.Path);
        var fallback = await viewModel.NavigateAsync(
            "missing/file.txt", TreeEntryKind.Blob, BrowserReference.Named("refs/heads/main"), CancellationToken.None);

        Assert.Equal(BrowserPathSelection.Fallback, fallback);
        Assert.True(viewModel.IsRootSelected);
        Assert.Contains("missing/file.txt", viewModel.Banner);
    }

    [Fact]
    public Task OverlayRequest_FixedShaRespectsPreCancellation() => UiThread.Run(async () =>
    {
        var first = Commit("a.txt", "one\n", "First");
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        await tab.FileHistory.OpenAsync(new PathHistoryQuery(first, "a.txt", IsFolder: false, Follow: true));
        Assert.Equal(first, tab.FileHistory.FixedCommitSha);
        var opened = new List<BrowserOpenRequest>();
        var flow = CreateFlow(opened);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await flow.OpenFileHistoryFromOverlayAsync(tab, cancellation.Token);

        Assert.Empty(opened);
    });

    [Fact]
    public async Task NavigateAsync_DuringRefSwitch_RetriesAndReportsReferenceChanged()
    {
        Commit("a.txt", "one\n", "First");
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var host = new Host();
        var loads = new List<TaskCompletionSource<string>>();
        var expansionStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var expansionGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var a = BrowserReference.Named("refs/heads/a");
        var b = BrowserReference.Named("refs/heads/b");
        async Task<IReadOnlyList<TreeEntry>> ListAsync(string treeish, CancellationToken token)
        {
            if (treeish == "dir-oid")
            {
                expansionStarted.TrySetResult();
                await expansionGate.Task.WaitAsync(token);
                return [new TreeEntry("100644", TreeEntryKind.Blob, "file-oid", 1, "a.txt")];
            }

            return [new TreeEntry("040000", TreeEntryKind.Tree, "dir-oid", null, "dir")];
        }

        using var viewModel = new RepoBrowserViewModel(
            session,
            new RepoTreeCache(),
            host,
            "repo",
            a,
            _ => true,
            (_, _) =>
            {
                var load = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                loads.Add(load);
                return load.Task;
            },
            ListAsync);
        var initial = viewModel.InitializeAsync();
        loads[0].SetResult("a");
        await initial;

        var navigate = viewModel.NavigateAsync("dir/a.txt", TreeEntryKind.Blob, a, CancellationToken.None);
        await expansionStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var selectB = viewModel.SelectReferenceAsync(b);
        loads[1].SetResult("b");
        await selectB;

        Assert.Equal(
            BrowserPathSelection.ReferenceChanged,
            await navigate.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal(b.Value, viewModel.Reference);
    }

    [Fact]
    public async Task NavigateAsync_UnavailableRefOrFailedFolder_ReturnsFailedWithoutReplacingTheError()
    {
        Commit("a.txt", "one\n", "First");
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var host = new Host();
        using var missing = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", "refs/heads/missing");
        await missing.InitializeAsync();
        Assert.False(missing.IsAvailable);
        var missingBanner = missing.Banner;
        var missingResult = await missing.NavigateAsync(
            "a.txt", TreeEntryKind.Blob, BrowserReference.Named("refs/heads/missing"), CancellationToken.None);
        Assert.Equal(BrowserPathSelection.Failed, missingResult);
        Assert.Equal(missingBanner, missing.Banner);
        Assert.Null(missing.SelectedRow);

        async Task<IReadOnlyList<TreeEntry>> ListAsync(string treeish, CancellationToken token)
        {
            if (treeish == "dir-oid")
            {
                await Task.Yield();
                throw new IOException("folder read failed");
            }

            return [new TreeEntry("040000", TreeEntryKind.Tree, "dir-oid", null, "dir")];
        }

        using var failedExpansion = new RepoBrowserViewModel(
            session,
            new RepoTreeCache(),
            host,
            "repo",
            BrowserReference.Named("refs/heads/main"),
            _ => true,
            (_, _) => Task.FromResult("commit"),
            ListAsync);
        await failedExpansion.InitializeAsync();
        var expansionResult = await failedExpansion.NavigateAsync(
            "dir/a.txt", TreeEntryKind.Blob, BrowserReference.Named("refs/heads/main"), CancellationToken.None);
        Assert.Equal(BrowserPathSelection.Failed, expansionResult);
        Assert.Equal("Could not read this folder.", failedExpansion.Banner);
        Assert.DoesNotContain("does not exist", failedExpansion.Banner, StringComparison.Ordinal);
        Assert.Null(failedExpansion.SelectedRow);
    }

    [Fact]
    public async Task NavigateAsync_ValidatesFolderAndFileKinds()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.WriteFile("dir/b.txt", "two\n");
        _repo.Commit("Base");
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var host = new Host();
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", "main");
        await viewModel.InitializeAsync();
        var reference = BrowserReference.Named("refs/heads/main");

        var fileAsFolder = await viewModel.NavigateAsync("a.txt", TreeEntryKind.Tree, reference, CancellationToken.None);
        Assert.Equal(BrowserPathSelection.Fallback, fileAsFolder);
        Assert.Contains("a.txt does not exist at", viewModel.Banner, StringComparison.Ordinal);
        Assert.True(viewModel.IsRootSelected);

        var folderAsFile = await viewModel.NavigateAsync("dir", TreeEntryKind.Blob, reference, CancellationToken.None);
        Assert.Equal(BrowserPathSelection.Fallback, folderAsFile);
        Assert.Contains("dir does not exist at", viewModel.Banner, StringComparison.Ordinal);
        Assert.True(viewModel.IsRootSelected);
    }

    [Fact]
    public async Task NavigateAsync_AfterInFlightRekey_ReportsReferenceChangedAndKeepsSelection()
    {
        Commit("a.txt", "one\n", "First");
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var host = new Host();
        var registry = new BrowserWindowRegistry<object>();
        var window = registry.Add(_repo.RepoPath, "refs/heads/a", (_, _) => new object());
        var loads = new List<TaskCompletionSource<string>>();
        var a = BrowserReference.Named("refs/heads/a");
        var b = BrowserReference.Named("refs/heads/b");
        using var viewModel = new RepoBrowserViewModel(
            session,
            new RepoTreeCache(),
            host,
            "repo",
            a,
            reference => registry.TryRekey(window, reference.Value, out _),
            (_, _) =>
            {
                var load = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                loads.Add(load);
                return load.Task;
            },
            (_, _) => Task.FromResult<IReadOnlyList<TreeEntry>>(
                [new TreeEntry("100644", TreeEntryKind.Blob, "oid", 1, "b.txt")]));
        var initial = viewModel.InitializeAsync();
        loads[0].SetResult("a");
        await initial;
        var selectB = viewModel.SelectReferenceAsync(b);
        var navigate = viewModel.NavigateAsync("b.txt", TreeEntryKind.Blob, a, CancellationToken.None);
        loads[1].SetResult("b");
        await selectB;

        Assert.Equal(BrowserPathSelection.ReferenceChanged, await navigate);
        Assert.Equal(b.Value, viewModel.Reference);
        Assert.Null(viewModel.SelectedRow);
        Assert.True(registry.TryGet(_repo.RepoPath, b.Value, out var found));
        Assert.Same(window, found);
    }

    private static RepoBrowserFileFlow CreateFlow(List<BrowserOpenRequest> opened)
    {
        var version = 0L;
        return new RepoBrowserFileFlow(
            () => ++version,
            (_, request, _) => opened.Add(request));
    }

    [Fact]
    public Task OlderHeadResolution_FinishingAfterNewerFixedRequest_IsRejectedAsStale() => UiThread.Run(async () =>
    {
        var head = Commit("a.txt", "one\n", "First");
        var runner = new GitRunner(_repo.Runner.ExecutablePath);
        using var tab = await TestTab.OpenAsync(_repo, _ui, runner: runner);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.StartGate = gate.Task;
        var versions = new BrowserRequestVersions();
        var accepted = new List<BrowserOpenRequest>();
        var flow = new RepoBrowserFileFlow(
            () => versions.Reserve(),
            (_, request, version) =>
            {
                if (versions.TryAccept(tab.RepoPath, request.Reference.Value, version))
                {
                    accepted.Add(request);
                }
            });

        var older = flow.OpenFileHistoryFromWorkingCopyAsync(tab, "a.txt");
        await flow.OpenFileHistoryAtCommitAsync(tab, head, "b.txt");
        runner.StartGate = Task.CompletedTask;
        gate.SetResult();
        await older;

        var request = Assert.Single(accepted);
        Assert.Equal("b.txt", request.Path);
        Assert.True(request.Reference.IsSnapshot);
        Assert.Equal(head, request.Reference.Value);
    });

    private string Commit(string path, string text, string message)
    {
        _repo.WriteFile(path, text);
        _repo.Commit(message);
        return _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
    }

    private sealed class Host : IRepoBrowserHost, IDisposable
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public void Dispose()
        {
            _ = RefsChanged;
            _ = Closed;
        }
    }
}
