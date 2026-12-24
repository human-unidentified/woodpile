using System.Runtime.CompilerServices;
using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserViewModelTests
{
    [Fact]
    public async Task InitializeAsync_Branch_ResolvesCommitAndBuildsTitle()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new FakeHost(), "harbor", "main");

        await viewModel.InitializeAsync();

        Assert.Equal("Browse: harbor @ main", viewModel.Title);
        Assert.Equal(head, viewModel.CommitSha);
        Assert.Equal(head[..7], viewModel.ShortSha);
        Assert.True(viewModel.IsAvailable);
        Assert.False(viewModel.HasBanner);
    }

    [Fact]
    public async Task InitializeAsync_FullSha_ShowsShortShaInTitle()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new FakeHost(), "harbor", head);

        await viewModel.InitializeAsync();

        Assert.Equal($"Browse: harbor @ {head[..7]}", viewModel.Title);
    }

    [Fact]
    public async Task InitializeAsync_UnknownRef_ShowsBannerAndIsNotAvailable()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new FakeHost(), "harbor", "gone");

        await viewModel.InitializeAsync();

        Assert.False(viewModel.IsAvailable);
        Assert.Equal("The ref 'gone' was not found.", viewModel.Banner);
    }

    [Fact]
    public async Task RefreshAsync_RepositoryFolderRemoved_ShowsRepositoryNotAvailable()
    {
        var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new FakeHost(), "harbor", "main");
        await viewModel.InitializeAsync();
        repo.Dispose();

        await viewModel.RefreshAsync();

        Assert.False(viewModel.IsAvailable);
        Assert.Equal("The repository is not available.", viewModel.Banner);
    }

    [Fact]
    public async Task HostClosed_RaisesCloseRequested()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var host = new FakeHost();
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "harbor", "main");
        var requested = 0;
        viewModel.CloseRequested += () => requested++;

        host.RaiseClosed();

        Assert.Equal(1, requested);
    }

    [Fact]
    public async Task RefsChanged_BranchMoved_ReadsTheNewCommit()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var host = new FakeHost();
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "harbor", "main");
        await viewModel.InitializeAsync();
        var first = viewModel.CommitSha;
        repo.WriteFile("b.txt", "b\n");
        repo.Commit("Second");
        var second = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        host.RaiseRefsChanged();
        await WaitUntilAsync(() => viewModel.CommitSha == second);

        Assert.NotEqual(first, second);
        Assert.Equal(second, viewModel.CommitSha);
    }

    [Fact]
    public async Task RefsChanged_HandsTheBackgroundTaskToTheObserver()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var host = new FakeHost();
        var observed = new List<Task>();
        using var viewModel = new RepoBrowserViewModel(
            session, new RepoTreeCache(), host, "harbor", "main", observeBackground: observed.Add);

        host.RaiseRefsChanged();

        var task = Assert.Single(observed);
        await task;
    }

    [Fact]
    public async Task Dispose_UnsubscribesFromTheTabAndIgnoresLaterEvents()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var host = new FakeHost();
        var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "harbor", "main");
        var requested = 0;
        viewModel.CloseRequested += () => requested++;
        Assert.True(host.HasSubscribers);

        viewModel.Dispose();
        host.RaiseRefsChanged();
        host.RaiseClosed();

        Assert.False(host.HasSubscribers);
        Assert.Equal(0, requested);
    }

    [Fact]
    public async Task OpenAndClose_20Times_FreesTheModel()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var host = new FakeHost();
        var cache = new RepoTreeCache();
        var references = new List<WeakReference>();
        for (var i = 0; i < 20; i++)
        {
            references.AddRange(await OpenAndCloseAsync(session, cache, host));
        }

        Assert.False(host.HasSubscribers);
        await Task.Delay(10);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.True(cache.Count > 0);
        Assert.All(references, reference => Assert.False(reference.IsAlive));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference[]> OpenAndCloseAsync(RepoSession session, RepoTreeCache cache, FakeHost host)
    {
        var viewModel = new RepoBrowserViewModel(session, cache, host, "harbor", "main");
        await viewModel.InitializeAsync();
        var folder = viewModel.Rows.RowAt(0);
        await viewModel.ExpandAsync(folder);
        viewModel.SelectedRow = viewModel.Rows.RowAt(1);
        await viewModel.RefreshAsync();
        var rows = viewModel.Rows;
        var row = viewModel.Rows.RowAt(0);
        viewModel.Dispose();
        return [new WeakReference(viewModel), new WeakReference(rows), new WeakReference(row)];
    }

    private static TempRepo CreateRepo() =>
        SharedStart.Create(nameof(RepoBrowserViewModelTests), repo =>
        {
            repo.WriteFile("a.txt", "a\n");
            repo.WriteFile("lib/b.txt", "b\n");
            repo.Commit("First");
        });

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
    }

    private sealed class FakeHost : IRepoBrowserHost
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public bool HasSubscribers => RefsChanged is not null || Closed is not null;

        public void RaiseRefsChanged() => RefsChanged?.Invoke();

        public void RaiseClosed() => Closed?.Invoke();
    }
}
