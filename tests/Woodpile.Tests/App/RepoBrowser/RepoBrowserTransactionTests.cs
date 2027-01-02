using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserTransactionTests
{
    [Fact]
    public async Task ReentrantSelection_WaitsUntilAllSubscribersSeePublishedState()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new Host();
        var registry = new BrowserWindowRegistry<object>();
        var window = registry.Add(repo.RepoPath, "refs/heads/a", (_, _) => new object());
        var loads = new List<Load>();
        var a = BrowserReference.Named("refs/heads/a");
        var b = BrowserReference.Named("refs/heads/b");
        var c = BrowserReference.Named("refs/heads/c");
        using var vm = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", a,
            reference => registry.TryRekey(window, reference.Value, out _),
            (reference, token) =>
            {
                var load = new Load(reference, token);
                loads.Add(load);
                return load.Task;
            },
            (tree, _) => Task.FromResult<IReadOnlyList<TreeEntry>>(
                [new TreeEntry("100644", TreeEntryKind.Blob, tree, 1, tree)]));
        var initial = vm.InitializeAsync();
        loads[0].Complete("a");
        await initial;
        vm.SelectedRow = vm.Rows.RowAt(0);
        Task? selectC = null;
        vm.Rows.CollectionChanged += (_, _) =>
        {
            if (vm.Reference == b.Value)
            {
                Assert.Equal("b", vm.CommitSha);
                Assert.Equal("b^{tree}", vm.Rows.RowAt(0).Name);
                Assert.True(registry.TryGet(repo.RepoPath, b.Value, out var registered));
                Assert.Same(window, registered);
                vm.SelectedRow = null;
                selectC = vm.SelectReferenceAsync(c);
            }
        };
        var sawB = false;
        vm.PropertyChanged += (_, _) =>
        {
            if (vm.Reference == b.Value)
            {
                sawB = true;
                Assert.Equal("b", vm.CommitSha);
                Assert.Equal("b^{tree}", vm.Rows.RowAt(0).Name);
                Assert.True(registry.TryGet(repo.RepoPath, b.Value, out _));
                Assert.Equal(2, loads.Count);
            }
        };

        var selectB = vm.SelectReferenceAsync(b);
        loads[1].Complete("b");
        await selectB;
        Assert.True(sawB);
        Assert.NotNull(selectC);
        Assert.Equal(3, loads.Count);
        loads[2].Complete("c");
        await selectC;
        Assert.Equal(c.Value, vm.Reference);
        Assert.Equal("c", vm.CommitSha);
    }

    [Fact]
    public async Task RefsChangedDuringSelectionAndDispose_LateResultsDoNotPublishOrFillCache()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new Host();
        var cache = new RepoTreeCache();
        var loads = new List<Load>();
        var a = BrowserReference.Named("refs/heads/a");
        var b = BrowserReference.Named("refs/heads/b");
        using var vm = new RepoBrowserViewModel(session, cache, host, "repo", a, _ => true,
            (reference, token) =>
            {
                var load = new Load(reference, token);
                loads.Add(load);
                return load.Task;
            },
            (tree, _) => Task.FromResult<IReadOnlyList<TreeEntry>>(
                [new TreeEntry("100644", TreeEntryKind.Blob, tree, 1, tree)]));
        var initial = vm.InitializeAsync();
        loads[0].Complete("a");
        await initial;
        var select = vm.SelectReferenceAsync(b);
        host.RaiseRefsChanged();
        Assert.Equal(b.Value, loads[2].Reference);
        vm.Dispose();
        cache.Clear();
        loads[1].Complete("old");
        loads[2].Complete("late");
        await select;
        Assert.Empty(vm.Rows);
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public async Task DisposeDuringTreeRead_LateEntriesCannotFillReleasedCache()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var cache = new RepoTreeCache();
        var entries = new TaskCompletionSource<IReadOnlyList<TreeEntry>>();
        using var vm = new RepoBrowserViewModel(session, cache, new Host(), "repo", Ref("a"), _ => true,
            (_, _) => Task.FromResult("commit"), (_, _) => entries.Task);
        var loading = vm.InitializeAsync();
        vm.Dispose();
        await loading.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        entries.SetResult([new TreeEntry("100644", TreeEntryKind.Blob, "oid", 1, "late.txt")]);
        Assert.Equal(0, cache.Count);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public async Task SelectPath_LateExpansionDoesNotOverwriteManualSelection()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var children = new TaskCompletionSource<IReadOnlyList<TreeEntry>>();
        using var vm = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "repo", Ref("a"), _ => true,
            (_, _) => Task.FromResult("commit"),
            (tree, _) => tree == "folder"
                ? children.Task
                : Task.FromResult<IReadOnlyList<TreeEntry>>(
                [
                    new TreeEntry("040000", TreeEntryKind.Tree, "folder", null, "src"),
                    new TreeEntry("100644", TreeEntryKind.Blob, "other", 1, "other.txt"),
                ]));
        await vm.InitializeAsync();
        var selecting = vm.SelectPathAsync("src/file.txt");
        vm.SelectedRow = vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "other.txt");
        children.SetResult([new TreeEntry("100644", TreeEntryKind.Blob, "file", 1, "file.txt")]);
        await selecting;
        Assert.Equal("other.txt", vm.SelectedRow?.Path);
    }

    [Fact]
    public async Task Refresh_PreservesManualSelectionMadeWhileLoading()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var loads = new List<Load>();
        using var vm = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "repo", Ref("a"), _ => true,
            (reference, token) =>
            {
                var load = new Load(reference, token);
                loads.Add(load);
                return load.Task;
            },
            (_, _) => Task.FromResult<IReadOnlyList<TreeEntry>>(
            [
                new TreeEntry("100644", TreeEntryKind.Blob, "a", 1, "a.txt"),
                new TreeEntry("100644", TreeEntryKind.Blob, "b", 1, "b.txt"),
            ]));
        var initial = vm.InitializeAsync();
        loads[0].Complete("first");
        await initial;
        vm.SelectedRow = vm.Rows.RowAt(0);
        var refresh = vm.RefreshAsync();
        vm.SelectedRow = vm.Rows.RowAt(1);
        loads[1].Complete("second");
        await refresh;
        Assert.Equal("b.txt", vm.SelectedRow?.Path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Refresh_DoesNotRestoreManuallyClearedSelection(bool clearDuringLoad)
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var entries = new TaskCompletionSource<IReadOnlyList<TreeEntry>>();
        var calls = 0;
        var rows = new[] { new TreeEntry("100644", TreeEntryKind.Blob, "oid", 1, "same.txt") };
        using var vm = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "repo", Ref("a"), _ => true,
            (_, _) => Task.FromResult(++calls == 1 ? "first" : "second"),
            (tree, _) => tree == "second^{tree}" ? entries.Task : Task.FromResult<IReadOnlyList<TreeEntry>>(rows));
        await vm.InitializeAsync();
        vm.SelectedRow = vm.Rows.RowAt(0);
        if (!clearDuringLoad)
        {
            vm.SelectedRow = null;
        }

        var refresh = vm.RefreshAsync();
        Assert.False(refresh.IsCompleted);
        if (clearDuringLoad)
        {
            vm.SelectedRow = null;
        }

        entries.SetResult(rows);
        await refresh;
        Assert.Null(vm.SelectedRow);
        Assert.False(vm.HasSelection);
        Assert.Null(vm.CurrentSelection);
    }

    [Fact]
    public async Task SelectPath_WaitsForAnExpansionAlreadyInProgress()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var children = new TaskCompletionSource<IReadOnlyList<TreeEntry>>();
        using var vm = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "repo", Ref("a"), _ => true,
            (_, _) => Task.FromResult("commit"),
            (tree, _) => tree == "folder"
                ? children.Task
                : Task.FromResult<IReadOnlyList<TreeEntry>>(
                    [new TreeEntry("040000", TreeEntryKind.Tree, "folder", null, "src")]));
        await vm.InitializeAsync();
        var expansion = vm.ExpandAsync(vm.Rows.RowAt(0));
        var selecting = vm.SelectPathAsync("src/file.txt");
        Assert.False(selecting.IsCompleted);
        children.SetResult([new TreeEntry("100644", TreeEntryKind.Blob, "file", 1, "file.txt")]);
        await Task.WhenAll(expansion, selecting);
        Assert.Equal("src/file.txt", vm.SelectedRow?.Path);
    }

    [Fact]
    public async Task SelectPath_WaitsForInitialLoad()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var loads = new List<Load>();
        using var vm = CreateControlled(session, new Host(), loads);
        var initial = vm.InitializeAsync();
        var selection = vm.SelectPathAsync("same.txt");
        Assert.False(selection.IsCompleted);
        loads[0].Complete("commit");
        await Task.WhenAll(initial, selection);
        Assert.Equal("same.txt", vm.SelectedRow?.Path);
        Assert.False(vm.HasBanner);
    }

    [Fact]
    public async Task Reset_CannotClearRestoredSelection()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new Host();
        var a = BrowserReference.Named("refs/heads/a");
        var b = BrowserReference.Named("refs/heads/b");
        using var vm = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", a, _ => true,
            (reference, _) => Task.FromResult(reference),
            (_, _) => Task.FromResult<IReadOnlyList<TreeEntry>>(
                [new TreeEntry("100644", TreeEntryKind.Blob, "oid", 1, "same.txt")]));
        await vm.InitializeAsync();
        vm.SelectedRow = vm.Rows.RowAt(0);
        vm.Rows.CollectionChanged += (_, _) =>
        {
            Assert.Equal("same.txt", vm.SelectedRow?.Path);
            vm.SelectedRow = null;
        };

        await vm.SelectReferenceAsync(b);
        Assert.Equal("same.txt", vm.SelectedRow?.Path);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DisposeFromNotification_DoesNotRestoreReleasedRows(bool fromReset)
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var a = BrowserReference.Named("refs/heads/a");
        var vm = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "repo", a, _ => true,
            (reference, _) => Task.FromResult(reference),
            (_, _) => Task.FromResult<IReadOnlyList<TreeEntry>>(
                [new TreeEntry("100644", TreeEntryKind.Blob, "oid", 1, "same.txt")]));
        if (fromReset)
        {
            vm.Rows.CollectionChanged += (_, _) => vm.Dispose();
        }
        else
        {
            vm.PropertyChanged += (_, _) => vm.Dispose();
        }

        await vm.InitializeAsync();
        Assert.Empty(vm.Rows);
        vm.Dispose();
    }

    [Fact]
    public async Task OccupiedDestination_PreservesWindowAndRefreshesOriginalRef()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var registry = new BrowserWindowRegistry<object>();
        var window = registry.Add(repo.RepoPath, "refs/heads/a", (_, _) => new object());
        var a = BrowserReference.Named("refs/heads/a");
        var b = BrowserReference.Named("refs/heads/b");
        var loads = new List<Load>();
        BrowserReference? activated = null;
        using var vm = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "repo", a,
            reference => registry.TryRekey(window, reference.Value, out _),
            (reference, token) =>
            {
                var load = new Load(reference, token);
                loads.Add(load);
                return load.Task;
            },
            (_, _) => Task.FromResult<IReadOnlyList<TreeEntry>>(
                [new TreeEntry("100644", TreeEntryKind.Blob, "oid", 1, "same.txt")]),
            reference => activated = reference);
        var initial = vm.InitializeAsync();
        loads[0].Complete("a");
        await initial;
        vm.SelectedRow = vm.Rows.RowAt(0);
        var select = vm.SelectReferenceAsync(b);
        var occupied = registry.Add(repo.RepoPath, b.Value, (_, _) => new object());
        loads[1].Complete("b");
        await select;

        Assert.Equal(a.Value, vm.Reference);
        Assert.Equal("a", vm.CommitSha);
        Assert.Equal("same.txt", vm.SelectedRow?.Path);
        Assert.Equal(b, activated);
        Assert.True(registry.TryGet(repo.RepoPath, b.Value, out var found));
        Assert.Same(occupied, found);
        var refresh = vm.RefreshAsync();
        Assert.Equal(a.Value, loads[2].Reference);
        loads[2].Complete("a2");
        await refresh;
        Assert.Equal("a2", vm.CommitSha);
    }

    [Fact]
    public async Task OutOfOrderLoads_OnlyLastReferencePublishes()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var loads = new List<Load>();
        using var vm = CreateControlled(session, new Host(), loads);
        var a = vm.SelectReferenceAsync(Ref("a"));
        var b = vm.SelectReferenceAsync(Ref("b"));
        var c = vm.SelectReferenceAsync(Ref("c"));
        loads[2].Complete("C");
        await c;
        loads[0].Complete("A");
        loads[1].Complete("B");
        await Task.WhenAll(a, b);
        Assert.Equal(Ref("c").Value, vm.Reference);
        Assert.Equal("C", vm.CommitSha);
        Assert.True(loads[0].Token.IsCancellationRequested);
        Assert.True(loads[1].Token.IsCancellationRequested);
    }

    [Fact]
    public async Task InvalidInput_CancelsPendingSelection()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var loads = new List<Load>();
        using var vm = CreateControlled(session, new Host(), loads);
        var initial = vm.InitializeAsync();
        loads[0].Complete("initial");
        await initial;
        var pending = vm.SelectReferenceAsync(Ref("b"));

        Assert.False(await vm.SelectInputAsync(string.Empty));
        await pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        loads[1].Complete("late");
        Assert.Equal(Ref("initial").Value, vm.Reference);
        Assert.Equal("initial", vm.CommitSha);
        Assert.Equal("Enter a ref or commit.", vm.Banner);
    }

    [Fact]
    public async Task SupersededInput_DoesNotReportSuccess()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var loads = new List<Load>();
        using var vm = CreateControlled(session, new Host(), loads);
        var initial = vm.InitializeAsync();
        loads[0].Complete("initial");
        await initial;
        var old = vm.SelectInputAsync("refs/heads/b");
        var current = vm.SelectInputAsync("refs/heads/c");
        Assert.False(await old.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        loads[2].Complete("current");
        Assert.True(await current);
        loads[1].Complete("late");
        Assert.Equal("refs/heads/c", vm.Reference);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RefreshOrRefsChanged_ReloadsPendingReference(bool refsChanged)
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new Host();
        var loads = new List<Load>();
        using var vm = CreateControlled(session, host, loads);
        var pending = vm.SelectReferenceAsync(Ref("b"));
        if (refsChanged)
        {
            host.RaiseRefsChanged();
        }
        else
        {
            _ = vm.RefreshAsync();
        }

        Assert.Equal(Ref("b").Value, loads[1].Reference);
        loads[1].Complete("B2");
        loads[0].Complete("B1");
        await pending;
        Assert.Equal(Ref("b").Value, vm.Reference);
        Assert.Equal("B2", vm.CommitSha);
    }

    [Fact]
    public async Task Snapshot_IgnoresRefsChangedAndRefreshesOnRequest()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new Host();
        var loads = new List<Load>();
        using var vm = CreateControlled(session, host, loads);
        var snapshot = BrowserReference.Snapshot(new string('a', 64));
        var select = vm.SelectReferenceAsync(snapshot);
        host.RaiseRefsChanged();
        Assert.Single(loads);
        loads[0].Complete(snapshot.Value);
        await select;
        var refresh = vm.RefreshAsync();
        Assert.Equal(snapshot.Value, loads[1].Reference);
        loads[1].Complete(snapshot.Value);
        await refresh;
    }

    [Fact]
    public async Task FailedSwitchPreservesOldState_ButFailedRefreshClearsIt()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var loads = new List<Load>();
        using var vm = CreateControlled(session, new Host(), loads);
        var initial = vm.InitializeAsync();
        loads[0].Complete("A");
        await initial;
        var oldRow = vm.Rows.RowAt(0);
        var select = vm.SelectReferenceAsync(Ref("b"));
        loads[1].Fail(new IOException("missing"));
        await select;
        Assert.Equal(Ref("initial").Value, vm.Reference);
        Assert.Equal("A", vm.CommitSha);
        Assert.Same(oldRow, vm.Rows.RowAt(0));
        Assert.True(vm.HasBanner);

        var refresh = vm.RefreshAsync();
        Assert.Equal(Ref("initial").Value, loads[2].Reference);
        loads[2].Fail(new IOException("missing"));
        await refresh;
        Assert.False(vm.IsAvailable);
        Assert.Empty(vm.CommitSha);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public async Task StaleFailureCannotReplaceNewState()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var loads = new List<Load>();
        using var vm = CreateControlled(session, new Host(), loads);
        var old = vm.SelectReferenceAsync(Ref("a"));
        var current = vm.SelectReferenceAsync(Ref("b"));
        loads[1].Complete("B");
        await current;
        loads[0].Fail(new IOException("old failure"));
        await old;
        Assert.Equal(Ref("b").Value, vm.Reference);
        Assert.Equal("B", vm.CommitSha);
        Assert.False(vm.HasBanner);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeferredRequests_CompleteWhenSupersededOrDisposed(bool dispose)
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var loads = new List<Load>();
        using var vm = CreateControlled(session, new Host(), loads);
        Task? displaced = null;
        Task? deferred = null;
        Task? refresh = null;
        vm.Rows.CollectionChanged += (_, _) =>
        {
            if (vm.Reference == Ref("a").Value)
            {
                displaced = vm.SelectReferenceAsync(Ref("b"));
                deferred = vm.SelectReferenceAsync(Ref("c"));
                refresh = vm.RefreshAsync();
            }
        };
        var initial = vm.SelectReferenceAsync(Ref("a"));
        loads[0].Complete("A");
        await initial;
        Assert.NotNull(displaced);
        Assert.NotNull(deferred);
        Assert.NotNull(refresh);
        await Task.WhenAll(displaced, deferred).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(Ref("c").Value, loads[1].Reference);
        if (dispose)
        {
            vm.Dispose();
        }
        else
        {
            var next = vm.SelectReferenceAsync(Ref("d"));
            loads[2].Complete("D");
            await next;
        }

        await refresh.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        loads[1].Complete("late");
        Assert.Equal(dispose ? Ref("a").Value : Ref("d").Value, vm.Reference);
    }

    private static BrowserReference Ref(string name) => BrowserReference.Named($"refs/heads/{name}");

    private static RepoBrowserViewModel CreateControlled(RepoSession session, Host host, List<Load> loads) =>
        new(session, new RepoTreeCache(), host, "repo", Ref("initial"), _ => true,
            (reference, token) =>
            {
                var load = new Load(reference, token);
                loads.Add(load);
                return load.Task;
            },
            (_, _) => Task.FromResult<IReadOnlyList<TreeEntry>>(
                [new TreeEntry("100644", TreeEntryKind.Blob, "oid", 1, "same.txt")]));

    private sealed class Host : IRepoBrowserHost
    {
        public event Action? RefsChanged;
        public event Action? Closed;
        public void RaiseRefsChanged() => RefsChanged?.Invoke();
        public void RaiseClosed() => Closed?.Invoke();
    }

    private sealed class Load(string reference, CancellationToken token)
    {
        private readonly TaskCompletionSource<string> _source = new();
        public string Reference { get; } = reference;
        public CancellationToken Token { get; } = token;
        public Task<string> Task => _source.Task;
        public void Complete(string value) => _source.SetResult(value);
        public void Fail(Exception exception) => _source.SetException(exception);
    }
}
