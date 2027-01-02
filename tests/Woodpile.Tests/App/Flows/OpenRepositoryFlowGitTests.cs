using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class OpenRepositoryFlowGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-openflow-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();

    private SettingsStore Store => new(Path.Combine(_folder, "settings.json"));

    public void Dispose()
    {
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public async Task Cancel_OpensNothing()
    {
        var viewModel = await StartAsync();
        _dialogs.Answer(null);

        await viewModel.OpenFlow.RunAsync();

        Assert.IsType<OpenRepositoryDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Empty(viewModel.Tabs);
        Assert.Empty(Store.Load().RecentRepositories);
    }

    [Fact]
    public async Task Name_IsSavedForTheRepository()
    {
        var viewModel = await StartAsync();

        await OpenAsync(viewModel, _repo.RepoPath, "Orders API");

        Assert.Equal("Orders API", Assert.Single(viewModel.Tabs).Title);
        Assert.Equal("Orders API", Assert.Single(viewModel.RecentRepositories).Name);
        Assert.Equal("Orders API", Assert.Single(Store.Load().Repositories.Values).DisplayName);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task UntouchedName_KeepsTheSavedName()
    {
        var viewModel = await StartAsync();
        viewModel.SetRepositoryDisplayName(_repo.RepoPath, "Orders API");

        await OpenAsync(viewModel, _repo.RepoPath, name: null);

        var request = Assert.IsType<OpenRepositoryDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal("Orders API", request.SavedName(_repo.RepoPath));
        Assert.Equal("Orders API", Assert.Single(viewModel.Tabs).Title);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task ClearedName_ReturnsTheFolderName()
    {
        var viewModel = await StartAsync();
        viewModel.SetRepositoryDisplayName(_repo.RepoPath, "Orders API");

        await OpenAsync(viewModel, _repo.RepoPath, "");

        Assert.Equal(Path.GetFileName(_repo.RepoPath), Assert.Single(viewModel.Tabs).Title);
        Assert.Empty(Store.Load().Repositories);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task Subfolder_NamesTheRepository()
    {
        var subfolder = Directory.CreateDirectory(Path.Combine(_repo.RepoPath, "sub")).FullName;
        var viewModel = await StartAsync();

        await OpenAsync(viewModel, subfolder, "Orders API");

        var tab = Assert.Single(viewModel.Tabs);
        Assert.Equal("Orders API", tab.Title);
        Assert.Equal("Orders API", viewModel.GetRepositorySettings(tab.RepoPath).DisplayName);
        Assert.Empty(viewModel.GetRepositorySettings(subfolder).DisplayName);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task FailedOpen_SavesNoName()
    {
        var viewModel = await StartAsync();

        await OpenAsync(viewModel, Path.Combine(_folder, "gone"), "Orders API");

        Assert.Empty(viewModel.Tabs);
        Assert.Empty(Store.Load().Repositories);
    }

    private async Task OpenAsync(MainWindowViewModel viewModel, string folder, string? name)
    {
        _dialogs.Answer(new OpenRepositoryDialogResult(folder, name));
        await viewModel.OpenFlow.RunAsync();
        await _ui.WaitForObservedAsync();
    }

    private async Task<MainWindowViewModel> StartAsync()
    {
        var viewModel = new MainWindowViewModel(
            Store,
            null,
            new PlatformShell(),
            _ui,
            _dialogs,
            Path.Combine(_folder, "cache"),
            _ => null);
        await viewModel.InitializeAsync();
        return viewModel;
    }

    private async Task CloseAllTabsAsync(MainWindowViewModel viewModel)
    {
        foreach (var tab in viewModel.Tabs.ToList())
        {
            viewModel.CloseTab(tab);
        }

        await _ui.WaitForObservedAsync();
    }
}
