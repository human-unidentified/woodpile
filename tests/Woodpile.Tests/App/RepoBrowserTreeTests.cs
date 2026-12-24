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
    public async Task KeyboardHelpers_ExpandDescendCollapseAndAscend()
    {
        using var repo = CreateRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;
        var src = Find(viewModel, "src");

        await viewModel.ExpandOrDescendAsync(src);
        Assert.True(src.IsExpanded);
        await viewModel.ExpandOrDescendAsync(src);
        Assert.Equal("src/lib", viewModel.SelectedRow?.Path);
        viewModel.CollapseOrAscend(viewModel.SelectedRow!);
        Assert.Same(src, viewModel.SelectedRow);
        viewModel.CollapseOrAscend(src);
        Assert.False(src.IsExpanded);
        Assert.Equal(["docs", "src", "папка", "alpha.txt", "Zeta.txt"], Names(viewModel));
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
        var expanding = viewModel.ExpandAsync(src);
        viewModel.Dispose();
        gate.Open();
        await expanding;

        Assert.Empty(viewModel.Rows);
        Assert.False(src.IsExpanded);
        Assert.False(src.IsLoading);
        Assert.False(browser.Host.HasSubscribers);
    }

    [Fact]
    public async Task RefreshAsync_UnknownRef_ClearsTheTree()
    {
        using var repo = CreateRepo();
        repo.Branch("temp");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "harbor", "temp");
        await viewModel.InitializeAsync();
        Assert.True(viewModel.Rows.Count > 0);
        repo.Run("branch", "-D", "temp");

        await viewModel.RefreshAsync();

        Assert.False(viewModel.IsAvailable);
        Assert.Empty(viewModel.Rows);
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

        public void Close() => _open.Reset();

        public void Open() => _open.Set();

        public void Log(CommandLogEntry entry) => Assert.True(_open.Wait(TimeSpan.FromSeconds(30)));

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
