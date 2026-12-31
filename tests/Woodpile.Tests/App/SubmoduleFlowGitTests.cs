using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Running;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.SubmoduleTestHelpers;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class SubmoduleFlowGitTests : IDisposable
{
    private readonly TempRepo _child = CreateChild();
    private readonly TempRepo _repo;
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-submodule-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly string _recorded;
    private readonly GitRunner _runner;
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public SubmoduleFlowGitTests()
    {
        _repo = CreateParentWithSubmodule(_child);
        _repo.Run("-C", SubmodulePath, "switch", "--quiet", "--detach");
        _recorded = Head();
        _runner = new GitRunner(_repo.Runner.ExecutablePath);
    }

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
        _child.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task UpdateThatLeavesACommit_Asks(bool confirm) => UiThread.Run(async () =>
    {
        var head = CommitInSubmodule();
        await OpenAsync();
        var sheetIsOpen = true;
        _dialogs.Answer(confirm, () => sheetIsOpen = _tab.Progress.IsVisible);

        await _main.Submodule.UpdateAsync(_tab);

        var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
        Assert.True(request.Dangerous);
        Assert.Equal([$"{SubmodulePath} ({head[..7]})"], request.Items);
        Assert.False(sheetIsOpen);
        Assert.Equal(confirm ? _recorded : head, Head());
    });

    [Fact]
    public Task UpdateThatLeavesSeveralCommits_SaysHowToFindThoseThatTheListCuts() => UiThread.Run(async () =>
    {
        _repo.Run("submodule", "--quiet", "add", _child.RepoPath, "libs/other");
        _repo.Run("-C", "libs/other", "switch", "--quiet", "--detach");
        CommitInSubmodule();
        CommitInSubmodule("libs/other");
        await OpenAsync();
        _dialogs.Answer(false);

        await _main.Submodule.UpdateAsync(_tab);

        var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(2, request.Items!.Count);
        Assert.EndsWith("open the submodules in the list and create a branch in each one. Then update again to see if any are left.", request.Detail);
    });

    [Fact]
    public Task UpdateThatLeavesNothing_AsksNothing() => UiThread.Run(async () =>
    {
        CommitInSubmodule();
        _repo.Run("-C", SubmodulePath, "branch", "kept");
        await OpenAsync();

        await _main.Submodule.UpdateAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        Assert.Equal(_recorded, Head());
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task CheckBeforeTheUpdate_ShowsTheProgressAndCanBeStopped(bool stop) => UiThread.Run(async () =>
    {
        var head = CommitInSubmodule();
        await OpenAsync();
        var gate = new TaskCompletionSource();
        _runner.StartGate = gate.Task;
        if (!stop)
        {
            _dialogs.Answer(false);
        }

        var update = _main.Submodule.UpdateAsync(_tab);

        Assert.True(_tab.Progress.IsRunning);
        if (stop)
        {
            _tab.Progress.RequestStop();
        }

        gate.SetResult();
        await update;

        Assert.Equal(stop ? 0 : 1, _dialogs.Shown.Count);
        Assert.Equal(stop, _tab.Progress.HasError);
        Assert.Equal(head, Head());
    });

    [Fact]
    public Task CommitDuringTheQuestion_StopsTheUpdate() => UiThread.Run(async () =>
    {
        CommitInSubmodule();
        await OpenAsync();
        var late = string.Empty;
        _dialogs.Answer(true, () => late = CommitInSubmodule());

        await _main.Submodule.UpdateAsync(_tab);

        Assert.StartsWith("Nothing was updated. ", _tab.Progress.Error);
        Assert.Equal(late, Head());
    });

    private async Task OpenAsync()
    {
        _main = TestMainViewModel.Create(new SettingsStore(Path.Combine(_folder, "settings.json")), _ui, _dialogs);
        _tab = await TestTab.OpenAsync(_repo, _ui, runner: _runner);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        // Becoming the active tab turns the watcher on again; these tests drive refreshes themselves.
        _tab.SetRefreshMode(RefreshMode.Paused);
    }

    private string CommitInSubmodule(string path = SubmodulePath)
    {
        _repo.Run(
            "-C", path, "-c", "user.name=Test", "-c", "user.email=test@example.com",
            "commit", "--quiet", "--allow-empty", "-m", "Only here");
        return Head();
    }

    private string Head() => _repo.Run("-C", SubmodulePath, "rev-parse", "HEAD").StandardOutput.Trim();
}
