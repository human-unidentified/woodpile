using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class FetchFlowGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-fetch-").FullName;
    private readonly string _remote = RemoteTestHelpers.CreateBareRemote();
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private SettingsStore _store = null!;
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public FetchFlowGitTests()
    {
        _repo.WriteFile("a.txt", "first");
        _repo.Commit("Add a file");
        _repo.Run("remote", "add", "origin", _remote);
        _repo.Run("push", "--quiet", "origin", "main");
        _repo.Run("tag", "v1");
        _repo.Run("push", "--quiet", "origin", "v1");
        _repo.Run("tag", "-d", "v1");
        _repo.Run("update-ref", "-d", "refs/remotes/origin/main");
    }

    public void Dispose()
    {
        _tab.Dispose();
        _repo.Dispose();
        RemoteTestHelpers.DeleteDirectory(_remote);
        TestDirectory.Delete(_folder);
    }

    private async Task OpenAsync()
    {
        _store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        _main = TestMainViewModel.Create(_store, _ui, _dialogs);
        _main.PersistPreferences();
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        // Becoming the active tab turns the watcher on again; these tests drive refreshes themselves.
        _tab.SetRefreshMode(RefreshMode.Paused);
    }

    [Fact]
    public Task Cancel_DoesNotFetchOrSave() => UiThread.Run(async () =>
    {
        await OpenAsync();

        var settings = File.ReadAllText(_store.SettingsPath);
        _dialogs.Answer(null);

        await _main.Fetch.RunAsync(_tab);

        Assert.Equal(new FetchDialogRequest(true, true, true, false), Assert.Single(_dialogs.Shown));
        Assert.Equal(settings, File.ReadAllText(_store.SettingsPath));
        Assert.Equal(string.Empty, _tab.Progress.Title);
        Assert.Empty(_repo.Run("tag", "--list").StandardOutput.Trim());
    });

    [Fact]
    public Task Confirm_FetchesAndSavesChoices() => UiThread.Run(async () =>
    {
        await OpenAsync();

        _dialogs.Answer(new FetchDialogResult(false, false, true, true));

        await _main.Fetch.RunAsync(_tab);

        Assert.Equal("v1", _repo.Run("tag", "--list").StandardOutput.Trim());
        var saved = _store.Load().Fetch;
        Assert.Equal((false, false, true, true), (saved.FromAllRemotes, saved.Prune, saved.AllTags, saved.OverwriteTags));
        Assert.Equal(ProgressKind.Network, _tab.Progress.Kind);
    });
}
