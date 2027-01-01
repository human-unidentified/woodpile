using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserFilterGitTests
{
    [Fact]
    public async Task PendingQuery_CannotActivateOldResult()
    {
        using var repo = new TempRepo();
        repo.WriteFile("old.txt", "old");
        repo.Commit("First");
        await using var fixture = await OpenAsync(repo);
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        vm.FilterText = "old";
        var timer = await WaitForFilterTimerAsync(fixture.Ui);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "old.txt"
            && !vm.IsFilterLoading);
        var old = vm.FilterResults[0];

        vm.FilterText = "missing";
        Assert.False(await vm.ActivateFilterResultAsync(old));
        Assert.Equal("missing", vm.FilterText);
        Assert.True(vm.IsRootSelected);
    }

    [Fact]
    public async Task PendingReload_CannotActivateMatchFromPreviousSnapshot()
    {
        using var repo = new TempRepo();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await OpenAsync(repo,
            resolve: async (reference, token) =>
            {
                if (reference == "refs/heads/other")
                {
                    await gate.Task.WaitAsync(token);
                    return "commit-b";
                }
                return "commit-a";
            },
            list: (_, _) => Task.FromResult<IReadOnlyList<TreeEntry>>(
                [new TreeEntry("100644", TreeEntryKind.Blob, "oid", 1, "same.txt")]),
            resolveTree: (_, _) => Task.FromResult("tree"),
            listAllPaths: (_, _) => Enumerate(["same.txt"]));
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        vm.FilterText = "same";
        var timer = await WaitForFilterTimerAsync(fixture.Ui);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "same.txt"
            && !vm.IsFilterLoading);
        var match = vm.FilterResults[0];

        var reload = vm.SelectInputAsync("refs/heads/other");
        Assert.False(await vm.ActivateFilterResultAsync(match));
        gate.SetResult();
        Assert.True(await reload);
        Assert.True(vm.IsRootSelected);
        Assert.Equal("same", vm.FilterText);
    }

    [Fact]
    public async Task NewSearch_CancelsPendingReveal()
    {
        using var repo = new TempRepo();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await OpenAsync(repo,
            resolve: (_, _) => Task.FromResult("commit-a"),
            list: async (tree, token) =>
            {
                if (tree == "folder-oid")
                {
                    started.TrySetResult();
                    await gate.Task.WaitAsync(token);
                    return [new TreeEntry("100644", TreeEntryKind.Blob, "file-oid", 1, "old.txt")];
                }
                return [new TreeEntry("040000", TreeEntryKind.Tree, "folder-oid", null, "folder")];
            },
            resolveTree: (_, _) => Task.FromResult("tree"),
            listAllPaths: (_, _) => Enumerate(["folder/old.txt", "new.txt"]));
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        vm.FilterText = "old";
        var timer = await WaitForFilterTimerAsync(fixture.Ui);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "folder/old.txt"
            && !vm.IsFilterLoading);
        var activation = vm.ActivateFilterResultAsync(vm.FilterResults[0]);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        vm.FilterText = "new";
        gate.SetResult();
        Assert.False(await activation);
        Assert.Equal("new", vm.FilterText);
        Assert.True(vm.IsRootSelected);
    }

    [Fact]
    public async Task EmptyRepository_CannotStartFilter()
    {
        using var repo = new TempRepo();
        await using var fixture = await OpenAsync(repo);
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();

        Assert.False(vm.CanFilterFiles);
        vm.FilterText = "anything";
        Assert.False(vm.IsFilterActive);
        Assert.False(vm.IsFilterLoading);
        Assert.Equal("This repository has no commits.", vm.TreeHint);
    }

    [Fact]
    public async Task UnbornBranch_ClearsActiveFilter()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a");
        repo.Commit("First");
        await using var fixture = await OpenAsync(repo);
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        vm.FilterText = "a";
        var timer = await WaitForFilterTimerAsync(fixture.Ui);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "a.txt"
            && !vm.IsFilterLoading);

        repo.Run("symbolic-ref", "HEAD", "refs/heads/unborn");
        Assert.True(await vm.SelectInputAsync("refs/heads/unborn"));

        Assert.Equal(string.Empty, vm.FilterText);
        Assert.False(vm.CanFilterFiles);
        Assert.False(vm.IsFilterActive);
        Assert.False(vm.IsFilterLoading);
        Assert.Empty(vm.FilterResults);
    }

    [Fact]
    public async Task SlowReveal_PreservesLaterDetailModeChoice()
    {
        using var repo = new TempRepo();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await OpenAsync(repo,
            resolve: (_, _) => Task.FromResult("commit-a"),
            list: async (tree, token) =>
            {
                if (tree == "folder-oid")
                {
                    started.TrySetResult();
                    await gate.Task.WaitAsync(token);
                    return [new TreeEntry("100644", TreeEntryKind.Blob, "file-oid", 1, "file.txt")];
                }
                return [new TreeEntry("040000", TreeEntryKind.Tree, "folder-oid", null, "folder")];
            },
            resolveTree: (_, _) => Task.FromResult("tree"),
            listAllPaths: (_, _) => Enumerate(["folder/file.txt"]));
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        vm.FilterText = "file";
        var timer = await WaitForFilterTimerAsync(fixture.Ui);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "folder/file.txt"
            && !vm.IsFilterLoading);

        var activation = vm.ActivateFilterResultAsync(vm.FilterResults[0]);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        vm.DetailMode = BrowserDetailMode.History;
        gate.SetResult();

        Assert.True(await activation);
        Assert.Equal("folder/file.txt", vm.SelectedPath);
        Assert.Equal(BrowserDetailMode.History, vm.DetailMode);
    }

    [Fact]
    public async Task GitPaths_WithTabAndLineFeed_RoundTripThroughFilterAndNavigation()
    {
        using var repo = new TempRepo();
        repo.WriteFile("source.txt", "content");
        repo.Commit("First");
        var blob = repo.Run("rev-parse", "HEAD:source.txt").StandardOutput.Trim();
        var tree = await repo.Runner.RunAsync(repo.RepoPath, ["mktree", "-z"], new GitOptions
        {
            StandardInput = $"100644 blob {blob}\tline\nfile.txt\0" +
                $"100644 blob {blob}\ttab\tfile.txt\0"
        }, cancellationToken: TestContext.Current.CancellationToken);
        var commit = repo.Run("commit-tree", tree.StandardOutput.Trim(), "-m", "Add paths").StandardOutput.Trim();
        repo.Run("update-ref", "refs/heads/main", commit);

        await using var fixture = await OpenAsync(repo);
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        vm.FilterText = "file.txt";
        var timer = await WaitForFilterTimerAsync(fixture.Ui);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 2
            && vm.FilterResults.Any(match => match.Path == "tab\tfile.txt")
            && vm.FilterResults.Any(match => match.Path == "line\nfile.txt")
            && !vm.IsFilterLoading);
        var tab = vm.FilterResults.Single(match => match.Path == "tab\tfile.txt");
        var line = vm.FilterResults.Single(match => match.Path == "line\nfile.txt");
        Assert.Equal("tab\\tfile.txt", tab.DisplayPath);
        Assert.Equal("line\\nfile.txt", line.DisplayPath);
        Assert.True(await vm.ActivateFilterResultAsync(tab));
        Assert.Equal("tab\tfile.txt", vm.SelectedPath);
        vm.FilterText = "line";
        await WaitUntilAsync(() => timer.IsEnabled);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "line\nfile.txt"
            && !vm.IsFilterLoading);
        Assert.True(await vm.ActivateFilterResultAsync(vm.FilterResults[0]));
        Assert.Equal("line\nfile.txt", vm.SelectedPath);
    }

    [Fact]
    public async Task ClearingFilter_ReleasesIndexAfterCacheEviction()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a");
        repo.Commit("First");
        var cache = new RepoTreeCache(pathListCapacity: 1);
        await using var fixture = await OpenAsync(repo, cache, resolveTree: (_, _) => Task.FromResult("tree"),
            listAllPaths: (_, _) => Enumerate(["a.txt"]));
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        vm.FilterText = "a";
        var timer = await WaitForFilterTimerAsync(fixture.Ui);
        timer.Tick();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "a.txt"
            && !vm.IsFilterLoading);
        var weak = GetCachedIndexWeakReference(cache);
        vm.ClearFilter();
        cache.SetPathList("other", ["other.txt"]);

        for (var attempt = 0; attempt < 3 && weak.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(weak.IsAlive);
        GC.KeepAlive(vm);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference GetCachedIndexWeakReference(RepoTreeCache cache)
    {
        Assert.True(cache.TryGetPathList("tree", out var paths));
        return new WeakReference(paths);
    }

    [Fact]
    public async Task FirstNonEmptyInput_BuildsPathsOnceByTreeOid_AndReusesTheIndex()
    {
        using var repo = new TempRepo();
        repo.WriteFile("src/a.txt", "a\n");
        repo.WriteFile("docs/a.txt", "a\n");
        repo.WriteFile("README.md", "readme\n");
        repo.Commit("First");
        repo.Branch("copy");
        var commitOid = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var treeOid = repo.Run("rev-parse", "HEAD^{tree}").StandardOutput.Trim();

        await using var fixture = await OpenAsync(repo);
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();

        Assert.Empty(fixture.ListCalls);
        Assert.Empty(fixture.ResolvedTrees);
        Assert.Equal(0, fixture.Cache.PathListCount);

        vm.FilterText = "A.TXT";
        var timer = await WaitForFilterTimerAsync(fixture.Ui);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() => vm.FilterResults.Count == 2 && !vm.IsFilterLoading);

        Assert.Equal(["docs/a.txt", "src/a.txt"], vm.FilterResults.Select(match => match.Path));
        Assert.Equal(commitOid, Assert.Single(fixture.ResolvedTrees));
        Assert.Equal(treeOid, Assert.Single(fixture.ListCalls));
        Assert.Equal(1, fixture.Cache.PathListCount);
        Assert.True(fixture.Cache.TryGetPathList(treeOid, out _));

        vm.FilterText = "SRC/A";
        await WaitUntilAsync(() => timer.IsEnabled);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "src/a.txt"
            && !vm.IsFilterLoading);
        Assert.Equal("src/a.txt", vm.FilterResults[0].Path);
        Assert.Single(fixture.ListCalls);
        Assert.Single(fixture.ResolvedTrees);

        vm.ClearFilter();
        Assert.False(vm.IsFilterActive);
        Assert.Empty(vm.FilterResults);
        vm.FilterText = "README";
        await WaitUntilAsync(() => timer.IsEnabled);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "README.md"
            && !vm.IsFilterLoading);
        Assert.Equal("README.md", vm.FilterResults[0].Path);
        Assert.Single(fixture.ListCalls);
        Assert.Single(fixture.ResolvedTrees);

        Assert.True(await vm.SelectInputAsync("refs/heads/copy"));
        await WaitUntilAsync(() => fixture.ResolvedTrees.Count >= 2 && fixture.Ui.Timers.Any(entry => entry.IsEnabled));
        fixture.Ui.Timers.Last(entry => entry.IsEnabled).Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterText == "README"
            && vm.FilterResults[0].Path == "README.md"
            && !vm.IsFilterLoading);
        Assert.Equal("README.md", vm.FilterResults[0].Path);
        Assert.Single(fixture.ListCalls);
    }

    [Fact]
    public async Task Filter_DebouncesTyping_ShowsLoadingNoMatchAndMoreMatches()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var paths = Enumerable.Range(0, 501).Select(index => $"dir/file-{index:D3}.txt").Append("other/readme.md").ToArray();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async IAsyncEnumerable<string> Source()
        {
            await gate.Task;
            foreach (var path in paths)
            {
                yield return path;
            }
        }

        await using var fixture = await OpenAsync(
            repo,
            resolveTree: (_, _) => Task.FromResult("tree-root"),
            listAllPaths: (_, _) => Source());
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();

        vm.FilterText = "file-";
        Assert.True(vm.IsFilterActive);
        Assert.True(vm.IsFilterLoading);
        Assert.Equal("Loading the file list...", vm.FilterLoadingText);
        Assert.False(vm.HasNoFilterMatches);
        Assert.Empty(vm.FilterResults);
        await WaitUntilAsync(() => fixture.ListCalls.Count == 1);
        gate.SetResult();
        var timer = await WaitForFilterTimerAsync(fixture.Ui);

        vm.FilterText = "file-5";
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "dir/file-500.txt"
            && !vm.IsFilterLoading
            && !vm.HasFilterMoreMatches
            && !vm.HasNoFilterMatches);
        Assert.Equal("dir/file-500.txt", vm.FilterResults[0].Path);
        Assert.False(vm.IsFilterLoading);
        Assert.False(vm.HasFilterMoreMatches);
        Assert.False(vm.HasNoFilterMatches);

        vm.FilterText = "file-";
        Assert.False(vm.IsFilterLoading);
        Assert.Single(vm.FilterResults);
        await WaitUntilAsync(() => timer.IsEnabled);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() => vm.FilterResults.Count == 500 && !vm.IsFilterLoading);
        Assert.True(vm.HasFilterMoreMatches);
        Assert.Contains("500", vm.FilterMoreText, StringComparison.Ordinal);
        Assert.Contains("501", vm.FilterMoreText, StringComparison.Ordinal);
        Assert.Equal("dir/file-000.txt", vm.FilterResults[0].Path);
        Assert.DoesNotContain(vm.FilterResults, match => match.Path == "dir/file-500.txt");

        vm.FilterText = "missing";
        await WaitUntilAsync(() => timer.IsEnabled);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() => vm.HasNoFilterMatches);
        Assert.Empty(vm.FilterResults);
        Assert.False(vm.IsFilterLoading);
        Assert.Equal("No files match this filter.", vm.FilterNoMatchText);
        Assert.False(vm.HasFilterError);
        Assert.False(vm.HasFilterMoreMatches);

        vm.FilterText = "file-";
        Assert.True(vm.IsFilterLoading);
        Assert.Equal("Filtering...", vm.FilterLoadingText);
        await WaitUntilAsync(() => timer.IsEnabled);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() => vm.FilterResults.Count == 500 && !vm.IsFilterLoading);
        Assert.Equal("tree-root", Assert.Single(fixture.ListCalls));

        vm.FilterSelectedMatch = vm.FilterResults.Single(match => match.Path == "dir/file-100.txt");
        vm.FilterText = "file-1";
        await WaitUntilAsync(() => timer.IsEnabled);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 100
            && !vm.IsFilterLoading
            && vm.FilterSelectedMatch?.Path == "dir/file-100.txt");
        Assert.Equal("dir/file-100.txt", vm.FilterSelectedMatch?.Path);
        vm.FilterText = "file-2";
        await WaitUntilAsync(() => timer.IsEnabled);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 100
            && vm.FilterResults[0].Path == "dir/file-200.txt"
            && !vm.IsFilterLoading
            && vm.FilterSelectedMatch is null);
        Assert.Null(vm.FilterSelectedMatch);
    }

    [Fact]
    public async Task FilterIndexFailure_ShowsRetry_DoesNotCachePartialIndex_AndRetryDoesNotAccumulate()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var cache = new RepoTreeCache();
        var calls = 0;
        var retryGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async IAsyncEnumerable<string> Source([EnumeratorCancellation] CancellationToken token)
        {
            var call = Interlocked.Increment(ref calls);
            if (call == 1)
            {
                yield return "broken/partial.txt";
                throw new IOException("stream broke");
            }

            await retryGate.Task.WaitAsync(token);
            yield return "src/retry-ok.txt";
        }

        await using var fixture = await OpenAsync(
            repo,
            cache,
            resolveTree: (_, _) => Task.FromResult("tree-root"),
            listAllPaths: (_, token) => Source(token));
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        vm.FilterText = "txt";
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() => vm.HasFilterError);

        Assert.True(vm.CanRetryFilter);
        Assert.True(vm.HasFilterError);
        Assert.Contains("Could not read the file list", vm.FilterErrorText);
        Assert.False(vm.IsFilterLoading);
        Assert.Empty(vm.FilterResults);
        Assert.Equal(0, cache.PathListCount);
        Assert.False(cache.TryGetPathList("tree-root", out _));
        Assert.Equal(1, calls);

        vm.RetryFilter();
        Assert.True(vm.IsFilterLoading);
        Assert.False(vm.HasFilterError);
        vm.RetryFilter();
        vm.RetryFilter();
        vm.RetryFilter();
        await WaitUntilAsync(() => calls == 2);
        Assert.Equal(2, calls);
        Assert.True(vm.IsFilterLoading);

        retryGate.SetResult();
        var timer = await WaitForFilterTimerAsync(fixture.Ui);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() => vm.FilterResults.Count == 1 && !vm.IsFilterLoading);
        Assert.Equal("src/retry-ok.txt", vm.FilterResults[0].Path);
        Assert.Equal(1, cache.PathListCount);
        Assert.True(cache.TryGetPathList("tree-root", out _));
        Assert.Equal(2, calls);

        await using var second = await OpenAsync(
            repo,
            cache,
            resolveTree: (_, _) => Task.FromResult("tree-root"),
            listAllPaths: (_, token) => Source(token));
        await second.ViewModel.InitializeAsync();
        second.ViewModel.FilterText = "retry";
        var secondTimer = await WaitForFilterTimerAsync(second.Ui);
        secondTimer.Tick();
        await second.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            second.ViewModel.FilterResults.Count == 1
            && second.ViewModel.FilterResults[0].Path == "src/retry-ok.txt"
            && !second.ViewModel.IsFilterLoading);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Typing_NewLetter_CancelsFilterScan_ButKeepsCompletedIndex()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var paths = (IReadOnlyList<string>)["old/one.txt", "new/one.txt", "other/two.txt"];
        var listCalls = 0;
        IAsyncEnumerable<string> Source()
        {
            Interlocked.Increment(ref listCalls);
            return Enumerate(paths);
        }

        await using var fixture = await OpenAsync(
            repo,
            resolveTree: (_, _) => Task.FromResult("tree-root"),
            listAllPaths: (_, _) => Source());
        var vm = fixture.ViewModel;
        var ui = fixture.Ui;
        ui.HasAccess = false;
        await vm.InitializeAsync();
        vm.FilterText = "old";
        var timer = await WaitForFilterTimerAsync(ui);
        ui.HoldNextInvoke = true;
        timer.Tick();
        await WaitUntilAsync(() => ui.HeldInvoke is not null);
        var stalePublication = ui.HeldInvoke!;

        vm.FilterText = "new";
        await WaitUntilAsync(() => timer.IsEnabled);
        var observed = ui.ObservedCount;
        timer.Tick();
        await ui.WaitForObservedAsync(observed);
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "new/one.txt"
            && !vm.IsFilterLoading);

        stalePublication();
        await ui.WaitForObservedAsync();
        Assert.Equal("new", vm.FilterText);
        Assert.Equal("new/one.txt", Assert.Single(vm.FilterResults).Path);
        Assert.Equal(1, listCalls);
    }

    [Fact]
    public async Task RefChange_CancelsOldIndexAndFilter_AndLateOldPathsNeverPublish()
    {
        using var repo = new TempRepo();
        var oldGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async IAsyncEnumerable<string> OldSource()
        {
            await oldGate.Task;
            yield return "old/stale.txt";
        }

        async IAsyncEnumerable<string> NewSource()
        {
            yield return "new/fresh.txt";
        }

        await using var fixture = await OpenAsync(
            repo,
            reference: "refs/heads/main",
            resolve: (reference, _) => Task.FromResult(reference == "refs/heads/other" ? "commit-b" : "commit-a"),
            list: (_, _) => Task.FromResult<IReadOnlyList<TreeEntry>>(
            [
                new TreeEntry("100644", TreeEntryKind.Blob, "oid", 1, "file.txt"),
            ]),
            resolveTree: (commit, _) => Task.FromResult(commit == "commit-b" ? "tree-b" : "tree-a"),
            listAllPaths: (tree, _) => tree == "tree-b" ? NewSource() : OldSource());
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        Assert.Equal("commit-a", vm.CommitSha);

        vm.FilterText = "txt";
        await WaitUntilAsync(() => fixture.ListCalls.Count == 1 && fixture.ListTokens.Count == 1);
        var oldToken = fixture.ListTokens.First();
        Assert.False(oldToken.IsCancellationRequested);

        Assert.True(await vm.SelectInputAsync("refs/heads/other"));
        await WaitUntilAsync(() => vm.CommitSha == "commit-b" && fixture.ListCalls.Count == 2 && fixture.ListTokens.Count == 2);
        var newToken = fixture.ListTokens.Last();
        Assert.True(oldToken.IsCancellationRequested);
        Assert.False(newToken.IsCancellationRequested);
        Assert.Equal(["tree-a", "tree-b"], fixture.ListCalls.ToArray());

        oldGate.SetResult();
        var timer = await WaitForFilterTimerAsync(fixture.Ui);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() => vm.FilterResults.Count == 1 && !vm.IsFilterLoading);
        Assert.Equal("new/fresh.txt", Assert.Single(vm.FilterResults).Path);
        Assert.False(fixture.Cache.TryGetPathList("tree-a", out _));
        Assert.True(fixture.Cache.TryGetPathList("tree-b", out _));
    }

    [Fact]
    public async Task Refresh_CancelsIndexAndFilter_BeforeBuildingAgain()
    {
        using var repo = new TempRepo();
        var tokens = new List<CancellationToken>();
        async IAsyncEnumerable<string> Source([EnumeratorCancellation] CancellationToken token)
        {
            lock (tokens)
            {
                tokens.Add(token);
            }

            await Task.Delay(Timeout.Infinite, token);
            yield return "never.txt";
        }

        await using var fixture = await OpenAsync(
            repo,
            resolve: (_, _) => Task.FromResult("commit-a"),
            list: (_, _) => Task.FromResult<IReadOnlyList<TreeEntry>>([]),
            resolveTree: (_, _) => Task.FromResult("tree-a"),
            listAllPaths: (_, token) => Source(token));
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        vm.FilterText = "never";
        await WaitUntilAsync(() => latestToken(tokens) is not null);
        var firstToken = latestToken(tokens)!.Value;
        Assert.False(firstToken.IsCancellationRequested);

        await vm.RefreshAsync();
        await WaitUntilAsync(() => latestToken(tokens) is { } second && second != firstToken);
        Assert.True(firstToken.IsCancellationRequested);
        var secondToken = latestToken(tokens)!.Value;
        Assert.False(secondToken.IsCancellationRequested);
        vm.Dispose();
        Assert.True(secondToken.IsCancellationRequested);

        static CancellationToken? latestToken(List<CancellationToken> values)
        {
            lock (values)
            {
                return values.Count > 0 ? values[^1] : null;
            }
        }
    }

    [Fact]
    public async Task Close_CancelsIndexAndFilter_AndDropsResults()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = CancellationToken.None;
        async IAsyncEnumerable<string> Source([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            token = cancellationToken;
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            yield return "never.txt";
        }

        var fixture = await OpenAsync(
            repo,
            resolveTree: (_, _) => Task.FromResult("tree-a"),
            listAllPaths: (_, cancellationToken) => Source(cancellationToken));
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        vm.FilterText = "file";
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.False(token.IsCancellationRequested);

        vm.Dispose();
        Assert.True(token.IsCancellationRequested);
        Assert.Empty(vm.FilterResults);
        Assert.False(vm.IsFilterActive);
        Assert.Equal(0, fixture.Cache.PathListCount);
        await fixture.Ui.WaitForObservedAsync();
        Assert.False(fixture.Host.HasSubscribers);
    }

    [Fact]
    public async Task ActivateFilterResult_ExpandsOnlyChosenChain_SelectsFile_AndDoesNotExpandSubmodule()
    {
        using var repo = new TempRepo();
        repo.WriteFile("src/deep/target.cs", "class Target {}\n");
        repo.WriteFile("docs/other.md", "other\n");
        repo.WriteFile("README.md", "readme\n");
        repo.Commit("First");
        var commit = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("update-index", "--add", "--cacheinfo", "160000", commit, "vendor/sub");
        repo.Run("commit", "--quiet", "-m", "Add gitlink");

        await using var fixture = await OpenAsync(repo);
        var vm = fixture.ViewModel;
        await vm.InitializeAsync();
        vm.FilterText = "target";
        var timer = await WaitForFilterTimerAsync(fixture.Ui);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "src/deep/target.cs"
            && !vm.IsFilterLoading);
        var match = Assert.Single(vm.FilterResults);
        Assert.Equal("src/deep/target.cs", match.Path);

        Assert.True(await vm.ActivateFilterResultAsync(match));

        Assert.False(vm.IsFilterActive);
        Assert.Equal("src/deep/target.cs", vm.SelectedRow?.Path);
        Assert.Equal(BrowserDetailMode.Contents, vm.DetailMode);
        Assert.True(vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "src").IsExpanded);
        Assert.True(vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "src/deep").IsExpanded);
        Assert.DoesNotContain("docs", vm.Rows.Cast<RepoTreeRow>().Where(row => row.IsExpanded).Select(row => row.Path));

        vm.FilterText = "vendor/sub";
        await WaitUntilAsync(() => timer.IsEnabled);
        timer.Tick();
        await fixture.Ui.WaitForObservedAsync();
        await WaitUntilAsync(() =>
            vm.FilterResults.Count == 1
            && vm.FilterResults[0].Path == "vendor/sub"
            && !vm.IsFilterLoading);
        Assert.True(await vm.ActivateFilterResultAsync(vm.FilterResults[0]));

        Assert.Equal("vendor/sub", vm.SelectedRow?.Path);
        Assert.True(vm.SelectedRow?.IsSubmodule);
        Assert.False(vm.SelectedRow?.IsFolder);
        Assert.True(vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "vendor").IsExpanded);
        Assert.False(vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "vendor/sub").IsExpanded);
    }

    private static async IAsyncEnumerable<string> Enumerate(IReadOnlyList<string> paths)
    {
        await Task.Yield();
        foreach (var path in paths)
        {
            yield return path;
        }
    }

    private static async Task<InlineUiTimer> WaitForFilterTimerAsync(InlineUiDispatcher ui)
    {
        await WaitUntilAsync(() => ui.Timers.Any(timer => timer.IsEnabled));
        return ui.Timers.Last(timer => timer.IsEnabled);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                Assert.Fail("The condition was not true before the timeout.");
            }

            await Task.Delay(10);
        }
    }

    private static async Task<FilterFixture> OpenAsync(
        TempRepo repo,
        RepoTreeCache? cache = null,
        string reference = "main",
        Func<string, CancellationToken, Task<string>>? resolve = null,
        Func<string, CancellationToken, Task<IReadOnlyList<TreeEntry>>>? list = null,
        Func<string, CancellationToken, Task<string>>? resolveTree = null,
        Func<string, CancellationToken, IAsyncEnumerable<string>>? listAllPaths = null)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var ops = new RepoTreeOps(repo.Runner);
        var ui = new InlineUiDispatcher();
        var treeCache = cache ?? new RepoTreeCache();
        var host = new Host();
        var resolvedTrees = new ConcurrentQueue<string>();
        var listCalls = new ConcurrentQueue<string>();
        var listTokens = new ConcurrentQueue<CancellationToken>();
        var resolveCommit = resolve ?? ((value, token) => ops.ResolveCommitAsync(session.RepoPath, value, token));
        var listEntries = list ?? ((treeish, token) => ops.ListAsync(session.RepoPath, treeish, token));
        var resolveRootTree = resolveTree ?? ((commit, token) => ops.ResolveTreeAsync(session.RepoPath, commit, token));
        var readPaths = listAllPaths ?? ((tree, token) => ops.ListAllPathsAsync(session.RepoPath, tree, token));
        var viewModel = new RepoBrowserViewModel(
            session, treeCache, host, "repo", BrowserReference.FromInitialReference(reference),
            _ => true,
            resolveCommit,
            listEntries,
            describeError: (summary, _) => summary,
            observeChild: task => ui.Observe(task, "Browse files filter"),
            resolveTree: async (commit, token) =>
            {
                resolvedTrees.Enqueue(commit);
                return await resolveRootTree(commit, token);
            },
            listAllPaths: (tree, token) =>
            {
                listCalls.Enqueue(tree);
                listTokens.Enqueue(token);
                return readPaths(tree, token);
            },
            ui: ui);
        return new FilterFixture(viewModel, ui, treeCache, host, resolvedTrees, listCalls, listTokens);
    }

    private sealed class FilterFixture(
        RepoBrowserViewModel viewModel,
        InlineUiDispatcher ui,
        RepoTreeCache cache,
        Host host,
        ConcurrentQueue<string> resolvedTrees,
        ConcurrentQueue<string> listCalls,
        ConcurrentQueue<CancellationToken> listTokens) : IAsyncDisposable
    {
        public RepoBrowserViewModel ViewModel { get; } = viewModel;

        public InlineUiDispatcher Ui { get; } = ui;

        public RepoTreeCache Cache { get; } = cache;

        public Host Host { get; } = host;

        public IReadOnlyCollection<string> ResolvedTrees => resolvedTrees;

        public IReadOnlyCollection<string> ListCalls => listCalls;

        public IReadOnlyCollection<CancellationToken> ListTokens => listTokens;

        public ValueTask DisposeAsync()
        {
            ViewModel.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Host : IRepoBrowserHost
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public bool HasSubscribers => RefsChanged is not null || Closed is not null;
    }
}
