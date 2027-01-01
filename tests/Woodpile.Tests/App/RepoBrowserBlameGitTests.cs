using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserBlameGitTests
{
    [Fact]
    public Task BlameShowCommit_ReadsHistoricalPathAfterRename_AndLocatesEntry() => UiThread.Run(async () =>
    {
        using var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile("old.txt", "alpha\nbeta\n");
        repo.Commit("One");
        var first = Head(repo);
        repo.Run("mv", "old.txt", "new.txt");
        repo.Commit("Rename");
        repo.WriteFile("new.txt", "alpha\nbeta2\n");
        repo.Commit("Edit");
        var head = Head(repo);
        var deps = new TestDependencies();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host);
        SelectRow(vm, "new.txt");
        vm.DetailMode = BrowserDetailMode.Blame;
        await WaitUntilAsync(() =>
            vm.Blame is { State: BlameState.Ready, Lines.Count: 2 } blame
            && blame.Model?.Commits.Any(commit => commit.Sha == first && commit.Path == "old.txt") == true);
        var model = Assert.IsType<BlameViewModel>(vm.Blame);
        model.GoToLine(1);
        var blamed = Assert.IsType<BlameCommit>(model.CurrentCommit);
        Assert.Equal(first, blamed.Sha);
        Assert.Equal("old.txt", blamed.Path);

        model.ShowCommit(blamed);

        await WaitUntilAsync(() =>
            vm.DetailMode == BrowserDetailMode.History
            && vm.History is { Entries.Count: >= 3, SelectedEntries.Count: 1, DiffLines.Count: > 0 } history
            && history.SelectedEntries[0].Sha == first
            && !history.IsDiffOutdated
            && history.DiffHeader.StartsWith("Changes in new.txt (file): ", StringComparison.Ordinal));
        var historyModel = vm.History!;
        Assert.False(historyModel.IsBlamePinned);
        Assert.False(historyModel.CanReturnToHistory);
        Assert.Null(historyModel.SelectionNotice);
        Assert.Equal(first, Assert.Single(historyModel.SelectedEntries).Sha);
        Assert.Equal("old.txt", historyModel.SelectedEntries[0].Path);
        Assert.Equal(
            $"Changes in new.txt (file): {historyModel.SelectedEntries[0].ShortSha} {historyModel.SelectedEntries[0].Subject}",
            historyModel.DiffHeader);
        Assert.Contains(historyModel.DiffLines!, line => line.Kind == DiffLineKind.Added && line.Text == "alpha");
        Assert.Equal(head, vm.CommitSha);
        Assert.Equal("refs/heads/main", vm.Reference);
        Assert.Equal("new.txt", historyModel.CurrentQuery?.Path);
        Assert.False(historyModel.CurrentQuery?.FirstParent ?? true);
    });

    [Fact]
    public Task BlameShowCommit_HiddenMergeCommit_SetsPinnedDiffAndReturnRestoresSelectionAndAnchor() => UiThread.Run(async () =>
    {
        using var repo = new TempRepo();
        var fixture = await CreateMergeRepoAsync(repo);
        var deps = new TestDependencies { HistoryFirstParent = true };
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host);
        SelectRow(vm, "a.txt");
        vm.DetailMode = BrowserDetailMode.History;
        await WaitUntilAsync(() =>
            vm.History is { HasReachedEnd: true, IsLoading: false, Entries.Count: 3 } history
            && history.Entries.All(entry => entry.Sha != fixture.SideSha));
        var historyModel = vm.History!;
        await historyModel.SetSelectionAsync([historyModel.Entries[0], historyModel.Entries[2]]);
        Assert.Equal(
            [fixture.MergeSha, fixture.BaseSha],
            historyModel.Entries
                .Where(entry => historyModel.SelectedEntries.Contains(entry))
                .Select(entry => entry.Sha));
        historyModel.FirstVisibleEntry = () => new FileHistoryPlace(fixture.BaseSha, 8.5, 2);
        var scrolls = new List<FileHistoryScrollRestore>();
        historyModel.ScrollRestoreRequested += (_, request) => scrolls.Add(request);

        vm.DetailMode = BrowserDetailMode.Blame;
        await WaitUntilAsync(() =>
            vm.Blame is { State: BlameState.Ready, Lines.Count: 3 } blame
            && blame.Model?.Commits.Any(commit => commit.Sha == fixture.SideSha) == true);
        var blame = Assert.IsType<BlameViewModel>(vm.Blame);
        blame.GoToLine(3);
        var sideCommit = Assert.IsType<BlameCommit>(blame.CurrentCommit);
        Assert.Equal(fixture.SideSha, sideCommit.Sha);
        Assert.Equal("Side", sideCommit.Summary);
        Assert.Equal("a.txt", sideCommit.Path);

        blame.ShowCommit(sideCommit);

        await WaitUntilAsync(() =>
            vm.DetailMode == BrowserDetailMode.History
            && vm.History is { IsBlamePinned: true, HasReachedEnd: true, IsLoading: false, DiffLines.Count: > 0 } pinned
            && pinned.DiffHeader == $"Changes in a.txt (file): {sideCommit.ShortSha} {sideCommit.Summary}");
        var pinned = vm.History!;
        Assert.Same(historyModel, pinned);
        Assert.True(pinned.IsBlamePinned);
        Assert.True(pinned.CanReturnToHistory);
        Assert.Equal(3, pinned.Entries.Count);
        Assert.All(pinned.Entries, entry => Assert.NotEqual(fixture.SideSha, entry.Sha));
        Assert.Empty(pinned.SelectedEntries);
        Assert.Null(pinned.SelectedEntry);
        Assert.Equal(
            $"Commit {sideCommit.ShortSha} from Blame is not listed in this path history.",
            pinned.SelectionNotice);
        Assert.Contains(pinned.DiffLines!, line => line.Kind == DiffLineKind.Added && line.Text == "three-side");
        Assert.DoesNotContain(pinned.DiffLines!, line => line.Text == "No changes");
        Assert.Equal(fixture.MergeSha, vm.CommitSha);
        Assert.Equal("refs/heads/main", vm.Reference);
        Assert.True(vm.HistoryFirstParent);
        Assert.True(pinned.CurrentQuery?.FirstParent);
        Assert.Equal(fixture.SideSha, sideCommit.Sha);

        await pinned.ReturnToHistoryAsync();

        Assert.False(pinned.IsBlamePinned);
        Assert.False(pinned.CanReturnToHistory);
        Assert.Null(pinned.SelectionNotice);
        Assert.Equal(
            [fixture.MergeSha, fixture.BaseSha],
            pinned.SelectedEntries.Select(entry => entry.Sha));
        Assert.StartsWith("Compare a.txt (file): ", pinned.DiffHeader);
        var scroll = Assert.Single(scrolls);
        Assert.False(scroll.IsNearest);
        Assert.Equal(fixture.BaseSha, scroll.Target.Sha);
        Assert.Equal(8.5, scroll.Target.Offset);
        Assert.Equal(2, scroll.Target.Index);

        await pinned.ShowBlameCommitAsync(pinned.CurrentQuery!, sideCommit, TestContext.Current.CancellationToken);
        Assert.True(pinned.IsBlamePinned);
        SelectRow(vm, "b.txt");
        await WaitUntilAsync(() =>
            pinned.Header == "History: b.txt (file)"
            && pinned.HasReachedEnd
            && !pinned.IsLoading
            && pinned.Entries.Count > 0);
        Assert.False(pinned.IsBlamePinned);
        Assert.False(pinned.CanReturnToHistory);
        Assert.Null(pinned.SelectionNotice);
        Assert.All(pinned.Entries, entry => Assert.Equal("b.txt", entry.Path));
        await pinned.ReturnToHistoryAsync();
        Assert.False(pinned.IsBlamePinned);
        Assert.All(pinned.Entries, entry => Assert.Equal("b.txt", entry.Path));
    });

    [Fact]
    public Task BlameShowCommit_RefChange_ClearsPinWithoutRestore() => UiThread.Run(async () =>
    {
        using var repo = new TempRepo();
        var fixture = await CreateMergeRepoAsync(repo);
        var deps = new TestDependencies { HistoryFirstParent = true };
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host);
        SelectRow(vm, "a.txt");
        vm.DetailMode = BrowserDetailMode.History;
        await WaitUntilAsync(() =>
            vm.History is { HasReachedEnd: true, IsLoading: false, Entries.Count: 3 } history);
        var historyModel = vm.History!;
        await historyModel.SetSelectionAsync([historyModel.Entries[0], historyModel.Entries[2]]);
        var sideCommit = new BlameCommit(
            fixture.SideSha,
            "Author",
            "author@example.com",
            DateTimeOffset.UnixEpoch,
            "Side",
            false,
            null,
            null,
            "a.txt");
        await historyModel.ShowBlameCommitAsync(historyModel.CurrentQuery!, sideCommit, TestContext.Current.CancellationToken);
        Assert.True(historyModel.IsBlamePinned);
        Assert.Equal($"Changes in a.txt (file): {sideCommit.ShortSha} {sideCommit.Summary}", historyModel.DiffHeader);

        await vm.SelectReferenceAsync(BrowserReference.Named("refs/heads/side"));
        await WaitUntilAsync(() =>
            vm.Reference == "refs/heads/side"
            && vm.History is { HasReachedEnd: true, IsLoading: false, Entries.Count: 2, SelectedEntries.Count: 1 } history
            && history.Entries.Count > 0);
        var changed = vm.History!;
        Assert.False(changed.IsBlamePinned);
        Assert.False(changed.CanReturnToHistory);
        Assert.Null(changed.SelectionNotice);
        Assert.Equal(fixture.SideSha, vm.CommitSha);
        Assert.Contains(changed.Entries, entry => entry.Sha == fixture.SideSha);
        Assert.StartsWith("Changes in a.txt (file): ", changed.DiffHeader);
        Assert.Equal([fixture.SideSha], changed.SelectedEntries.Select(entry => entry.Sha));
        await changed.ReturnToHistoryAsync();
        Assert.Equal([fixture.SideSha], changed.SelectedEntries.Select(entry => entry.Sha));
        Assert.Null(changed.SelectionNotice);
    });

    private static string Head(TempRepo repo) => repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

    private static Task<MergeFixture> CreateMergeRepoAsync(TempRepo repo)
    {
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile("a.txt", "one\ntwo\nthree\n");
        repo.WriteFile("b.txt", "b\n");
        repo.Commit("Base");
        var baseSha = Head(repo);
        repo.Branch("side");
        repo.WriteFile("a.txt", "one-main\ntwo\nthree\n");
        repo.Commit("Main");
        var mainSha = Head(repo);
        repo.Checkout("side");
        repo.WriteFile("a.txt", "one\ntwo\nthree-side\n");
        repo.Commit("Side");
        var sideSha = Head(repo);
        repo.Checkout("main");
        repo.Run("merge", "--no-ff", "side", "-m", "Merge side");
        var mergeSha = Head(repo);
        Assert.Contains("three-side", File.ReadAllText(Path.Combine(repo.RepoPath, "a.txt")));
        return Task.FromResult(new MergeFixture(baseSha, mainSha, sideSha, mergeSha));
    }

    private static void SelectRow(RepoBrowserViewModel vm, string path)
    {
        vm.SelectedRow = vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == path);
    }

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

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.True(condition(), "The condition was not true before the timeout.");
    }

    private sealed record MergeFixture(string BaseSha, string MainSha, string SideSha, string MergeSha);

    private sealed class TestDependencies
    {
        private SyntaxService? _syntax;

        public InlineUiDispatcher Ui { get; } = new() { UiContext = SynchronizationContext.Current };

        public SyntaxService Syntax => _syntax ??= new SyntaxService(Ui, HighlightFixture.CreateLoader(_ => { }), _ => { });

        public DiffDisplayViewModel Diff { get; } = new();

        public bool HistoryFirstParent { get; set; }

        public RepoBrowserDependencies Create() => new(
            Ui,
            Syntax,
            Diff,
            HistoryFirstParent: HistoryFirstParent);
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
