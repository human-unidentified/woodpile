using Woodpile.App.ViewModels;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RecentRepositoriesGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly TempRepo _library = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-recent-").FullName;
    private readonly InlineUiDispatcher _ui = new();

    private SettingsStore Store => new(Path.Combine(_folder, "settings.json"));

    public void Dispose()
    {
        _repo.Dispose();
        _library.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public async Task CloseTab_PutsTheRepositoryFirst()
    {
        var other = Path.Combine(_folder, "other");
        Store.Save(new Settings { OpenRepositories = [_repo.RepoPath], RecentRepositories = [other] });
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        await _ui.WaitForObservedAsync();
        var tab = Assert.Single(viewModel.Tabs);

        viewModel.CloseTab(tab);
        await _ui.WaitForObservedAsync();

        Assert.Equal([tab.RepoPath, other], viewModel.RecentRepositories.Select(item => item.Path));
        Assert.Equal([tab.RepoPath, other], Store.Load().RecentRepositories);
    }

    [Fact]
    public async Task CloseTab_OfAWorktree_DoesNotAddIt()
    {
        Commit(_repo);
        var worktree = Path.Combine(_folder, "worktree");
        _repo.Run("worktree", "add", "--quiet", "-b", "topic", worktree);

        await AssertCloseDoesNotAddAsync(worktree);
    }

    [Fact]
    public async Task CloseTab_OfASubmodule_DoesNotAddIt()
    {
        Commit(_library);
        _repo.Run("-c", "protocol.file.allow=always", "submodule", "add", "--quiet", _library.RepoPath, "lib");
        var submodule = Path.Combine(_repo.RepoPath, "lib");
        _repo.Run("-C", submodule, "config", "core.fsmonitor", "false");

        await AssertCloseDoesNotAddAsync(submodule);
    }

    [Fact]
    public async Task Open_KeepsFiftyRepositories()
    {
        var paths = Enumerable.Range(1, 50).Select(index => Path.Combine(_folder, $"repo-{index}")).ToList();
        Store.Save(new Settings { RecentRepositories = [.. paths] });
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        Assert.Equal(50, viewModel.RecentRepositories.Count);

        await viewModel.OpenRepositoryAsync(_repo.RepoPath);
        await _ui.WaitForObservedAsync();

        var recent = viewModel.RecentRepositories.Select(item => item.Path).ToList();
        Assert.Equal([viewModel.Tabs[0].RepoPath, .. paths.Take(49)], recent);
        viewModel.CloseTab(viewModel.Tabs[0]);
        await _ui.WaitForObservedAsync();
    }

    [Fact]
    public async Task RemoveRecent_KeepsTheRepositorySettings()
    {
        var path = Path.Combine(_folder, "api");
        Store.Save(new Settings
        {
            RecentRepositories = [path],
            Repositories = { [path] = new Settings.RepositorySettings { DisplayName = "Orders API" } },
        });
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        viewModel.RemoveRecentRepository(path);

        Assert.Empty(viewModel.RecentRepositories);
        Assert.True(viewModel.HasNoRecent);
        var saved = Store.Load();
        Assert.Empty(saved.RecentRepositories);
        Assert.Equal("Orders API", saved.Repositories[path].DisplayName);
    }

    private static void Commit(TempRepo repo)
    {
        repo.WriteFile("a.txt", "first");
        repo.Commit("Add a file");
    }

    private async Task AssertCloseDoesNotAddAsync(string path)
    {
        var viewModel = CreateViewModel();
        viewModel.LoadPreferences();
        await viewModel.OpenRepositoryAsync(path);
        await _ui.WaitForObservedAsync();
        var tab = Assert.Single(viewModel.Tabs);
        // The open also adds it. Remove it to see what the close does.
        viewModel.RemoveRecentRepository(tab.RepoPath);

        viewModel.CloseTab(tab);
        await _ui.WaitForObservedAsync();

        Assert.Empty(viewModel.RecentRepositories);
    }

    private MainWindowViewModel CreateViewModel() =>
        new(
            Store,
            null,
            new PlatformShell(),
            _ui,
            new FakeDialogs(),
            Path.Combine(_folder, "cache"),
            _ => null);
}
