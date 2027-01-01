using System.Collections.Specialized;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserTreeTests
{
    [Fact]
    public async Task InitializeAsync_ListsFoldersFirstThenFilesWithoutCase()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);

        Assert.Equal(["docs", "src", "папка", "alpha.txt", "Zeta.txt"], Names(browser.ViewModel));
        Assert.All(browser.ViewModel.Rows.Cast<RepoTreeRow>(), row => Assert.Equal(0, row.Depth));
    }

    [Fact]
    public async Task ExpandAsync_InsertsAllChildrenWithOneEvent()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var events = Track(browser.ViewModel);
        var src = Find(browser.ViewModel, "src");

        await browser.ViewModel.ExpandAsync(src);

        Assert.Equal(["docs", "src", "lib", "a.cs", "папка", "alpha.txt", "Zeta.txt"], Names(browser.ViewModel));
        var insert = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Add, insert.Action);
        Assert.Equal(2, insert.NewItems!.Count);
        Assert.Equal(2, insert.NewStartingIndex);
        Assert.Equal(1, Find(browser.ViewModel, "lib").Depth);
        Assert.True(src.IsExpanded);
        Assert.False(src.IsLoading);
    }

    [Fact]
    public async Task ExpandAsync_CyrillicFolder_ListsItsFile()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);

        await browser.ViewModel.ExpandAsync(Find(browser.ViewModel, "папка"));

        Assert.Contains("ф файл.txt", Names(browser.ViewModel));
    }

    [Fact]
    public async Task Collapse_RemovesAllDescendantsWithOneEventAndMovesSelectionToTheFolder()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;
        var src = Find(viewModel, "src");
        await viewModel.ExpandAsync(src);
        await viewModel.ExpandAsync(Find(viewModel, "lib"));
        viewModel.SelectedRow = Find(viewModel, "b.cs");
        var events = Track(viewModel);

        viewModel.Collapse(src);

        Assert.Equal(["docs", "src", "папка", "alpha.txt", "Zeta.txt"], Names(viewModel));
        var removal = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Remove, removal.Action);
        Assert.Equal(3, removal.OldItems!.Count);
        Assert.Same(src, viewModel.SelectedRow);
    }

    [Fact]
    public async Task ExpandAsync_AfterParentCollapsed_RestoresOpenSubfolders()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;
        await viewModel.ExpandAsync(Find(viewModel, "src"));
        await viewModel.ExpandAsync(Find(viewModel, "lib"));
        viewModel.Collapse(Find(viewModel, "src"));

        await viewModel.ExpandAsync(Find(viewModel, "src"));

        Assert.Contains("b.cs", Names(viewModel));
        Assert.True(Find(viewModel, "lib").IsExpanded);
    }

    [Fact]
    public async Task ExpandAsync_UsesTheSharedCacheInsteadOfGit()
    {
        using var repo = CreateRepo();
        var cache = new RepoTreeCache();
        await using var browser = await OpenAsync(repo, cache);
        var src = Find(browser.ViewModel, "src");
        cache.Set(src.Oid, [new TreeEntry("100644", TreeEntryKind.Blob, "0000", 1, "from-cache.txt")]);

        await browser.ViewModel.ExpandAsync(src);

        Assert.Contains("from-cache.txt", Names(browser.ViewModel));
        Assert.DoesNotContain("a.cs", Names(browser.ViewModel));
    }

    [Fact]
    public async Task RefreshAsync_NewCommit_KeepsOpenFoldersAndSelection()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;
        await viewModel.ExpandAsync(Find(viewModel, "src"));
        viewModel.SelectedRow = Find(viewModel, "a.cs");
        repo.WriteFile("src/c.cs", "c\n");
        repo.Commit("Second");

        await viewModel.RefreshAsync();

        Assert.Equal(["docs", "src", "lib", "a.cs", "c.cs", "папка", "alpha.txt", "Zeta.txt"], Names(viewModel));
        Assert.Equal("src/a.cs", viewModel.SelectedRow?.Path);
        Assert.True(Find(viewModel, "src").IsExpanded);
    }

    [Fact]
    public async Task RefreshAsync_SelectedFileRemoved_SelectsTheNearestExistingFolder()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;
        await viewModel.ExpandAsync(Find(viewModel, "src"));
        viewModel.SelectedRow = Find(viewModel, "a.cs");
        repo.Run("rm", "--quiet", "src/a.cs");
        repo.Commit("Remove a.cs");

        await viewModel.RefreshAsync();

        Assert.Equal("src", viewModel.SelectedRow?.Path);
    }

    [Fact]
    public async Task SelectRoot_IsDistinctFromNoSelectionAndSurvivesRefresh()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;
        Assert.True(viewModel.IsRootSelected);
        viewModel.SelectedRow = Find(viewModel, "src");
        viewModel.SelectedRow = null;
        Assert.False(viewModel.HasSelection);

        viewModel.SelectRoot();
        Assert.True(viewModel.HasSelection);
        Assert.True(viewModel.IsRootSelected);
        Assert.Null(viewModel.SelectedRow);
        Assert.Equal(string.Empty, viewModel.CurrentSelection?.Path);
        Assert.Equal(TreeEntryKind.Tree, viewModel.CurrentSelection?.Kind);
        Assert.Equal(viewModel.CommitSha, viewModel.CurrentSelection?.CommitSha);

        await viewModel.RefreshAsync();
        Assert.True(viewModel.HasSelection);
        Assert.True(viewModel.IsRootSelected);
        Assert.Null(viewModel.SelectedRow);

        viewModel.SelectedRow = Find(viewModel, "src");
        Assert.False(viewModel.IsRootSelected);
        Assert.True(viewModel.HasSelection);
    }

    [Fact]
    public async Task Breadcrumbs_SelectExistingAncestorOrRoot()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;
        await viewModel.ExpandAsync(Find(viewModel, "src"));
        await viewModel.ExpandAsync(Find(viewModel, "lib"));
        viewModel.SelectedRow = Find(viewModel, "b.cs");

        Assert.Equal(["harbor", "src", "lib", "b.cs"], viewModel.Breadcrumbs.Select(part => part.Name));
        viewModel.SelectBreadcrumb("src/lib");
        Assert.Equal("src/lib", viewModel.SelectedRow?.Path);
        viewModel.SelectBreadcrumb(string.Empty);
        Assert.True(viewModel.IsRootSelected);
        Assert.Equal(["harbor"], viewModel.Breadcrumbs.Select(part => part.Name));
    }

    [Fact]
    public async Task SelectPath_ExpandsCollapsedAncestors()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;

        await viewModel.SelectPathAsync("src/lib/b.cs");

        Assert.Equal("src/lib/b.cs", viewModel.SelectedRow?.Path);
        Assert.True(Find(viewModel, "src").IsExpanded);
        Assert.True(Find(viewModel, "lib").IsExpanded);
        Assert.False(viewModel.HasBanner);
    }

    [Fact]
    public async Task Refresh_RemovedTopLevelFile_SelectsRootAndWarns()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;
        viewModel.SelectedRow = Find(viewModel, "alpha.txt");
        repo.Run("rm", "--quiet", "alpha.txt");
        repo.Commit("Remove alpha");

        await viewModel.RefreshAsync();

        Assert.True(viewModel.IsRootSelected);
        Assert.Null(viewModel.SelectedRow);
        Assert.Contains("alpha.txt", viewModel.Banner);
        Assert.Contains(viewModel.ShortSha, viewModel.Banner);
    }

    [Fact]
    public async Task SelectPath_MissingChild_SelectsNearestFolderAndWarns()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;

        await viewModel.SelectPathAsync("src/lib/missing.cs");

        Assert.Equal("src/lib", viewModel.SelectedRow?.Path);
        Assert.Contains("src/lib/missing.cs", viewModel.Banner);
    }

    [Fact]
    public async Task Refresh_FolderReplacedByFile_SelectsParentAndWarns()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;
        await viewModel.ExpandAsync(Find(viewModel, "src"));
        viewModel.SelectedRow = Find(viewModel, "lib");
        repo.Run("rm", "-r", "--quiet", "src/lib");
        repo.WriteFile("src/lib", "file\n");
        repo.Commit("Replace folder");

        await viewModel.RefreshAsync();

        Assert.Equal("src", viewModel.SelectedRow?.Path);
        Assert.Contains("src/lib", viewModel.Banner);
    }

    [Fact]
    public async Task SelectedRowNotification_SeesTheNewSelectionState()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;
        viewModel.SelectRoot();
        var row = Find(viewModel, "src");
        var notified = false;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.SelectedRow))
            {
                notified = true;
                Assert.Same(row, viewModel.SelectedRow);
                Assert.False(viewModel.IsRootSelected);
                Assert.True(viewModel.HasSelection);
            }
        };

        viewModel.SelectedRow = row;
        Assert.True(notified);
    }

    [Fact]
    public async Task ToggleAsync_File_DoesNothing()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var events = Track(browser.ViewModel);

        await browser.ViewModel.ToggleAsync(Find(browser.ViewModel, "alpha.txt"));

        Assert.Empty(events);
    }

    [Fact]
    public async Task Dispose_WhileExpanding_CancelsAndLeavesTheRowsAlone()
    {
        using var repo = CreateRepo();
        using var gate = new GateLog();
        var browser = await OpenAsync(repo, runner: new GitRunner(repo.Runner.ExecutablePath, gate));
        var viewModel = browser.ViewModel;
        var src = Find(viewModel, "src");

        gate.Close();
        // A fast git ends before the first await. The closed gate must not block the thread that opens it.
        var expanding = Task.Run(() => viewModel.ExpandAsync(src), TestContext.Current.CancellationToken);
        await gate.Reached;
        viewModel.Dispose();
        gate.Open();
        await expanding;

        Assert.Empty(viewModel.Rows);
        Assert.False(src.IsExpanded);
        Assert.False(src.IsLoading);
        Assert.False(browser.Host.HasSubscribers);
    }

    [Fact]
    public async Task Refresh_DeletedBranchIsNotReplacedByTag_AndRestoresSelection()
    {
        using var repo = CreateRepo();
        repo.Branch("release");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("other.txt", "other");
        repo.Commit("Second");
        repo.Run("tag", "refs/heads/release");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "harbor",
            BrowserReference.Named("refs/heads/release"));
        await viewModel.InitializeAsync();
        await viewModel.SelectPathAsync("src/lib/b.cs");
        Assert.Equal("src/lib/b.cs", viewModel.SelectedPath);
        repo.Run("branch", "-D", "release");

        await viewModel.RefreshAsync();

        Assert.False(viewModel.IsAvailable);
        Assert.Equal("refs/heads/release", viewModel.Reference);
        Assert.Empty(viewModel.Rows);
        repo.Run("branch", "release", first);
        await viewModel.RefreshAsync();
        Assert.True(viewModel.IsAvailable);
        Assert.Equal(first, viewModel.CommitSha);
        Assert.Equal("src/lib/b.cs", viewModel.SelectedPath);
        Assert.False(viewModel.HasBanner);
    }

    [Fact]
    public async Task RefreshAsync_UnknownRef_ClearsTheTree()
    {
        using var repo = CreateRepo();
        repo.Branch("temp");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "harbor", "temp");
        await viewModel.InitializeAsync();
        Assert.True(viewModel.Rows.Count > 0);
        repo.Run("branch", "-D", "temp");

        await viewModel.RefreshAsync();

        Assert.False(viewModel.IsAvailable);
        Assert.Empty(viewModel.Rows);
    }

    [Fact]
    public async Task MissingPathBanner_ClearsAfterSelectingExistingRowSameRowOrRoot()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;

        await viewModel.SelectPathAsync("src/lib/missing.cs");
        Assert.Equal("src/lib", viewModel.SelectedRow?.Path);
        Assert.Contains("src/lib/missing.cs", viewModel.Banner);

        // Clicking the already selected nearest folder clears the stale warning.
        viewModel.SelectedRow = viewModel.SelectedRow;
        Assert.False(viewModel.HasBanner);

        await viewModel.SelectPathAsync("nowhere/missing.txt");
        Assert.True(viewModel.IsRootSelected);
        Assert.Contains("nowhere/missing.txt", viewModel.Banner);

        // Selecting the already selected root clears the stale warning too.
        viewModel.SelectRoot();
        Assert.True(viewModel.IsRootSelected);
        Assert.False(viewModel.HasBanner);

        await viewModel.SelectPathAsync("src/lib/missing.cs");
        Assert.True(viewModel.HasBanner);
        viewModel.SelectedRow = Find(viewModel, "alpha.txt");
        Assert.False(viewModel.HasBanner);
        Assert.Equal("alpha.txt", viewModel.SelectedRow?.Path);

        await viewModel.SelectPathAsync("src/lib/missing.cs");
        Assert.True(viewModel.HasBanner);
        viewModel.SelectedRow = Find(viewModel, "src");
        Assert.False(viewModel.HasBanner);
    }

    [Fact]
    public async Task RefAndUnavailableRefBanners_StayAfterSelectingExistingRow()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;

        Assert.False(await viewModel.SelectInputAsync(string.Empty));
        Assert.Equal("Enter a ref or commit.", viewModel.Banner);
        viewModel.SelectedRow = Find(viewModel, "alpha.txt");
        Assert.Equal("Enter a ref or commit.", viewModel.Banner);

        Assert.False(await viewModel.SelectInputAsync("refs/heads/no-such-branch"));
        Assert.True(viewModel.HasBanner);
        var failedRef = viewModel.Banner;
        viewModel.SelectedRow = Find(viewModel, "Zeta.txt");
        Assert.Equal(failedRef, viewModel.Banner);

        repo.Branch("temp");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var unavailable = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "harbor",
            BrowserReference.Named("refs/heads/temp"));
        await unavailable.InitializeAsync();
        repo.Run("branch", "-D", "temp");
        await unavailable.RefreshAsync();
        Assert.False(unavailable.IsAvailable);
        Assert.Contains("was not found", unavailable.Banner);
        unavailable.SelectRoot();
        Assert.Contains("was not found", unavailable.Banner);
    }

    [Fact]
    public async Task FolderReadErrorBanner_ClearsAfterSelectingAnExistingRow()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var vm = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "repo",
            BrowserReference.Named("refs/heads/main"), _ => true,
            (reference, _) => Task.FromResult(reference),
            (tree, _) => tree == "bad"
                ? Task.FromException<IReadOnlyList<TreeEntry>>(new IOException("unreadable"))
                : Task.FromResult<IReadOnlyList<TreeEntry>>(
                [
                    new TreeEntry("040000", TreeEntryKind.Tree, "bad", null, "bad"),
                    new TreeEntry("100644", TreeEntryKind.Blob, "file", 1, "file.txt"),
                ]));
        await vm.InitializeAsync();
        var folder = vm.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "bad");

        await vm.ExpandAsync(folder);

        Assert.Contains("Could not read this folder.", vm.Banner);
        vm.SelectedRow = vm.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "file.txt");
        Assert.False(vm.HasBanner);
    }

    private static async Task<Browser> OpenAsync(TempRepo repo, RepoTreeCache? cache = null, GitRunner? runner = null)
    {
        var session = await RepoSession.OpenAsync(runner ?? repo.Runner, repo.RepoPath);
        var host = new Host();
        var viewModel = new RepoBrowserViewModel(session, cache ?? new RepoTreeCache(), host, "harbor", "main");
        await viewModel.InitializeAsync();
        return new Browser(viewModel, host);
    }

    private static TempRepo CreateRepo() =>
        SharedStart.Create(nameof(RepoBrowserTreeTests), repo =>
        {
            repo.WriteFile("src/a.cs", "a\n");
            repo.WriteFile("src/lib/b.cs", "b\n");
            repo.WriteFile("docs/readme.md", "r\n");
            repo.WriteFile("папка/ф файл.txt", "x\n");
            repo.WriteFile("alpha.txt", "a\n");
            repo.WriteFile("Zeta.txt", "z\n");
            repo.Commit("First");
        });

    private static List<string> Names(RepoBrowserViewModel viewModel) =>
        viewModel.Rows.Cast<RepoTreeRow>().Select(row => row.Name).ToList();

    private static RepoTreeRow Find(RepoBrowserViewModel viewModel, string name) =>
        viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == name);

    private static List<NotifyCollectionChangedEventArgs> Track(RepoBrowserViewModel viewModel)
    {
        var events = new List<NotifyCollectionChangedEventArgs>();
        viewModel.Rows.CollectionChanged += (_, e) => events.Add(e);
        return events;
    }

    // Holds every git call after it finished, until Open. The call then ends only after the test
    // acts, whatever the speed of the machine.
    private sealed class GateLog : ICommandLog, IDisposable
    {
        private readonly ManualResetEventSlim _open = new(initialState: true);

        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Completes when a git call waits at the closed gate.
        public Task Reached => _reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

        public void Close() => _open.Reset();

        public void Open() => _open.Set();

        public void Log(CommandLogEntry entry)
        {
            if (!_open.IsSet)
            {
                _reached.TrySetResult();
            }

            Assert.True(_open.Wait(TimeSpan.FromSeconds(30)));
        }

        public void Dispose() => _open.Dispose();
    }

    private sealed class Host : IRepoBrowserHost
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public bool HasSubscribers => RefsChanged is not null || Closed is not null;
    }

    private sealed class Browser(RepoBrowserViewModel viewModel, Host host) : IAsyncDisposable
    {
        public RepoBrowserViewModel ViewModel { get; } = viewModel;

        public Host Host { get; } = host;

        public ValueTask DisposeAsync()
        {
            ViewModel.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
