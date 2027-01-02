using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RecentRepositoriesFlowGitTests : IDisposable
{
    private readonly TempRepo _first = new();
    private readonly TempRepo _second = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-recentflow-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();

    private SettingsStore Store => new(Path.Combine(_folder, "settings.json"));

    public void Dispose()
    {
        _first.Dispose();
        _second.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public async Task Cancel_ChangesNothing()
    {
        var viewModel = await StartAsync(_first.RepoPath);
        _dialogs.Answer(null);

        await viewModel.RecentFlow.ShowAsync();

        Assert.Empty(viewModel.Tabs);
        Assert.Equal([_first.RepoPath], Store.Load().RecentRepositories);
        var request = Assert.IsType<RecentRepositoriesDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal([new RecentRepositoryRow(_first.RepoPath, Path.GetFileName(_first.RepoPath), false)], request.Rows);
    }

    [Fact]
    public async Task Choice_OpensTheRepository()
    {
        var viewModel = await StartAsync(_first.RepoPath, _second.RepoPath);
        _dialogs.Answer(_second.RepoPath);

        await viewModel.RecentFlow.ShowAsync();
        await _ui.WaitForObservedAsync();

        Assert.Equal(_second.RepoPath, Assert.Single(viewModel.Tabs).RepoPath);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task ChoiceOfAnOpenRepository_ActivatesItsTab()
    {
        var viewModel = await StartAsync();
        await viewModel.OpenRepositoryAsync(_first.RepoPath);
        await viewModel.OpenRepositoryAsync(_second.RepoPath);
        await _ui.WaitForObservedAsync();
        var first = viewModel.Tabs[0];
        _dialogs.Answer(first.RepoPath);

        await viewModel.RecentFlow.ShowAsync();
        await _ui.WaitForObservedAsync();

        Assert.Equal(2, viewModel.Tabs.Count);
        Assert.Same(first, viewModel.ActiveTab);
        var request = Assert.IsType<RecentRepositoriesDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.All(request.Rows, row => Assert.True(row.IsOpen));
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task DeletedFolder_AsksAndRemoves()
    {
        var gone = Path.Combine(_folder, "gone");
        var viewModel = await StartAsync(gone);
        _dialogs.Answer(true);

        await viewModel.RecentFlow.OpenAsync(gone);

        var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal("Remove this repository from the list?", request.Question);
        Assert.Contains(gone, request.Detail);
        Assert.Empty(viewModel.RecentRepositories);
        Assert.Empty(Store.Load().RecentRepositories);
    }

    [Fact]
    public async Task DeletedFolder_Cancel_KeepsTheRow()
    {
        var gone = Path.Combine(_folder, "gone");
        var viewModel = await StartAsync(gone);
        _dialogs.Answer(false);

        await viewModel.RecentFlow.OpenAsync(gone);

        Assert.Equal([gone], viewModel.RecentRepositories.Select(item => item.Path));
        Assert.Empty(viewModel.Tabs);
    }

    [Fact]
    public async Task DisconnectedDrive_IsNotRemoved()
    {
        var offline = Path.Combine(_folder, "offline");
        var viewModel = await StartAsync(_ => throw new IOException("The network path was not found."), offline);

        // No answer is queued, so a question would fail the test.
        await viewModel.RecentFlow.OpenAsync(offline);

        Assert.Empty(_dialogs.Shown);
        Assert.Equal([offline], viewModel.RecentRepositories.Select(item => item.Path));
    }

    private Task<MainWindowViewModel> StartAsync(params string[] recent) => StartAsync(File.GetAttributes, recent);

    private async Task<MainWindowViewModel> StartAsync(Func<string, FileAttributes> readAttributes, params string[] recent)
    {
        Store.Save(new Settings { RecentRepositories = [.. recent] });
        var viewModel = new MainWindowViewModel(
            Store,
            null,
            new PlatformShell(),
            _ui,
            _dialogs,
            Path.Combine(_folder, "cache"),
            _ => null)
        {
            ReadAttributes = readAttributes,
        };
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
