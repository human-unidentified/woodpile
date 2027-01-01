using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepositoryNameGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-name-").FullName;
    private readonly InlineUiDispatcher _ui = new();

    public void Dispose()
    {
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    private SettingsStore Store => new(Path.Combine(_folder, "settings.json"));

    private string FolderName => Path.GetFileName(_repo.RepoPath);

    [Fact]
    public async Task Rename_ChangesTheTabAndTheRecentList()
    {
        var (viewModel, tab) = await OpenAsync();

        viewModel.SetRepositoryDisplayName(tab.RepoPath, " Orders API ");

        Assert.Equal("Orders API", tab.Title);
        Assert.Equal("Orders API", Assert.Single(viewModel.RecentRepositories).Name);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task EmptyName_ReturnsTheFolderName()
    {
        var (viewModel, tab) = await OpenAsync();
        viewModel.SetRepositoryDisplayName(tab.RepoPath, "Orders API");

        viewModel.SetRepositoryDisplayName(tab.RepoPath, "");

        Assert.Equal(FolderName, tab.Title);
        Assert.Equal(FolderName, Assert.Single(viewModel.RecentRepositories).Name);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task EmptyName_RemovesAnEmptySettingsEntry()
    {
        var (viewModel, tab) = await OpenAsync();
        viewModel.SetRepositoryDisplayName(tab.RepoPath, "Orders API");

        viewModel.SetRepositoryDisplayName(tab.RepoPath, "  ");

        Assert.Empty(Store.Load().Repositories);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task Name_IsInTheRecentListAfterARestart()
    {
        var (viewModel, tab) = await OpenAsync();
        viewModel.SetRepositoryDisplayName(tab.RepoPath, "Orders API");
        await CloseAllTabsAsync(viewModel);

        var restarted = CreateViewModel();
        await restarted.InitializeAsync();
        await _ui.WaitForObservedAsync();

        Assert.Equal("Orders API", Assert.Single(restarted.RecentRepositories).Name);
        await CloseAllTabsAsync(restarted);
    }

    [Fact]
    public async Task NameFromSettings_ChangesTheRecentList()
    {
        var (viewModel, tab) = await OpenAsync();

        var result = viewModel.CreateSettingsDialogResult(tab.RepoPath) with { RepositoryDisplayName = "Orders API" };
        viewModel.ApplySettingsDialogResult(result, tab.RepoPath);
        viewModel.ApplyRepositoryDisplayNames();

        Assert.Equal("Orders API", Assert.Single(viewModel.RecentRepositories).Name);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task WorktreeInRecent_KeepsItsFolderName()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        var worktree = Path.Combine(_folder, "linked");
        _repo.Run("worktree", "add", worktree, "-b", "side");
        var (viewModel, main) = await OpenAsync();
        await viewModel.OpenRepositoryAsync(worktree);
        await _ui.WaitForObservedAsync();

        viewModel.SetRepositoryDisplayName(main.RepoPath, "Orders API");

        Assert.Equal(["linked", "Orders API"], viewModel.RecentRepositories.Select(item => item.Name));
        await CloseAllTabsAsync(viewModel);
    }

    private async Task<(MainWindowViewModel ViewModel, RepoTabViewModel Tab)> OpenAsync()
    {
        var viewModel = CreateViewModel();
        viewModel.LoadPreferences();
        await viewModel.OpenRepositoryAsync(_repo.RepoPath);
        await _ui.WaitForObservedAsync();
        return (viewModel, viewModel.ActiveTab!);
    }

    private async Task CloseAllTabsAsync(MainWindowViewModel viewModel)
    {
        foreach (var tab in viewModel.Tabs.ToList())
        {
            viewModel.CloseTab(tab);
        }

        await _ui.WaitForObservedAsync();
    }

    private MainWindowViewModel CreateViewModel() =>
        new(Store, null, new PlatformShell(), _ui, new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);
}
