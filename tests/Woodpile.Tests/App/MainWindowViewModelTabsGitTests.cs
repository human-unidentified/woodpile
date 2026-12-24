using Woodpile.App.ViewModels;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class MainWindowViewModelTabsGitTests : IDisposable
{
    private readonly List<TempRepo> _repos = [new(), new(), new()];
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-tabs-").FullName;
    private readonly InlineUiDispatcher _ui = new();

    public void Dispose()
    {
        _repos.ForEach(repo => repo.Dispose());
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public async Task StartAfterAStartWithoutTabs_SelectsTheLastActiveTab()
    {
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        store.Save(new Settings
        {
            OpenRepositories = [.. _repos.Select(repo => repo.RepoPath)],
            ActiveRepository = _repos[1].RepoPath,
        });

        await CreateViewModel(opensWithoutTabs: true).InitializeAsync();
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        await _ui.WaitForObservedAsync();

        Assert.Same(viewModel.Tabs[1], viewModel.ActiveTab);
        foreach (var tab in viewModel.Tabs.ToList())
        {
            viewModel.CloseTab(tab);
        }

        await _ui.WaitForObservedAsync();
    }

    [Fact]
    public async Task CloseTab_OfTheActiveTab_SelectsItsNeighbor()
    {
        var viewModel = CreateViewModel();
        viewModel.LoadPreferences();
        foreach (var repo in _repos)
        {
            await viewModel.OpenRepositoryAsync(repo.RepoPath);
            await _ui.WaitForObservedAsync();
        }

        var tabs = viewModel.Tabs.ToList();
        Assert.Equal(3, tabs.Count);

        viewModel.ActiveTab = tabs[1];
        viewModel.CloseTab(tabs[1]);
        Assert.Equal([tabs[0], tabs[2]], viewModel.Tabs);
        Assert.Same(tabs[0], viewModel.ActiveTab);

        viewModel.CloseTab(tabs[0]);
        Assert.Same(tabs[2], viewModel.ActiveTab);

        viewModel.CloseTab(tabs[2]);
        Assert.Null(viewModel.ActiveTab);
        await _ui.WaitForObservedAsync();
    }

    private MainWindowViewModel CreateViewModel(bool opensWithoutTabs = false) =>
        new(
            new SettingsStore(Path.Combine(_folder, "settings.json")),
            null,
            new PlatformShell(),
            _ui,
            new FakeDialogs(),
            Path.Combine(_folder, "cache"))
        {
            OpensWithoutTabs = opensWithoutTabs,
        };
}
