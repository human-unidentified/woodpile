using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class UpdateAllFlowGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly TempRepo _other = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-update-all-").FullName;
    private readonly string _remotePath = RemoteTestHelpers.CreateBareRemote();
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public UpdateAllFlowGitTests() => RemoteTestHelpers.SeedRemote(_repo, _other, _remotePath);

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
        _other.Dispose();
        RemoteTestHelpers.DeleteDirectory(_remotePath);
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public Task FastForward_AsksNothingAndClosesTheSheet() => UiThread.Run(async () =>
    {
        var target = PushCommit("remote.txt");
        var worktree = Path.Combine(_folder, "topic");
        _repo.Run("worktree", "add", "--quiet", "--track", "-b", "topic", worktree, "origin/main");
        await OpenAsync();

        await _main.UpdateAll.RunAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        Assert.Equal(target, Sha("main"));
        Assert.False(_tab.Progress.IsVisible);
        Assert.Contains("topic  skipped, checked out in worktree ", _tab.Progress.Log);
        Assert.Equal("Update all: 1 updated, 0 rebased, 0 up to date, 1 skipped, 0 failed", _main.StatusMessage);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RebasedUpstream_MovesOnlyAfterTheConfirmation(bool confirm) => UiThread.Run(async () =>
    {
        var before = RebaseUpstream();
        _repo.Run("branch", "--track", "topic", "origin/main");
        _repo.Run("update-ref", "refs/heads/topic", $"{before}^");
        await OpenAsync();
        var sheetIsOpen = true;
        _dialogs.Answer(confirm, () => sheetIsOpen = _tab.Progress.IsVisible);

        await _main.UpdateAll.RunAsync(_tab);

        var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
        var target = Sha("origin/main");
        Assert.True(request.Dangerous);
        Assert.Equal([$"main (current): {before[..7]} to {target[..7]}"], request.Items);
        Assert.False(sheetIsOpen);
        Assert.Equal(confirm ? target : before, Sha("main"));
        Assert.Equal(confirm ? target : Sha(before + "^"), Sha("topic"));
        Assert.Equal(confirm, File.Exists(Path.Combine(_repo.RepoPath, "base.txt")));
        Assert.Equal(confirm ? 1 : 0, (await _tab.GetRewriteBackupsAsync()).Count);
        Assert.Equal(
            confirm ? "Update all: 1 updated, 1 rebased, 0 up to date, 0 skipped, 0 failed" : "Update all cancelled",
            _main.StatusMessage);
    });

    [Fact]
    public Task DivergedBranch_KeepsTheSheetOpenAndSavesNoPreference() => UiThread.Run(async () =>
    {
        PushCommit("remote.txt");
        _repo.WriteFile("own.txt", "own");
        _repo.Commit("Own");
        await OpenAsync();

        await _main.UpdateAll.RunAsync(_tab);

        Assert.True(_tab.Progress is { IsVisible: true, IsRunning: false, ShowLog: true, HasError: false, ShowOutput: false });
        Assert.Contains("main  diverged, 1 own commit, update it manually\n", _tab.Progress.Log);
        Assert.Equal("0 updated, 0 rebased, 0 up to date, 1 skipped, 0 failed", _tab.Progress.Detail);
        Assert.False(_main.ShowFullOutput);
    });

    [Fact]
    public Task FailedFetch_MovesNothing() => UiThread.Run(async () =>
    {
        PushCommit("remote.txt");
        _repo.Run("fetch", "--quiet");
        _repo.Run("remote", "add", "broken", Path.Combine(_folder, "missing"));
        var before = Sha("main");
        await OpenAsync();

        await _main.UpdateAll.RunAsync(_tab);

        Assert.Equal("Update all failed", _tab.Progress.Title);
        Assert.True(_tab.Progress.HasPendingError);
        Assert.Equal(before, Sha("main"));
    });

    [Fact]
    public Task FailedBranch_IsAnErrorWithTheReport() => UiThread.Run(async () =>
    {
        var before = RebaseUpstream();
        await OpenAsync();
        _dialogs.Answer(true, () => _repo.Run("commit", "--quiet", "--allow-empty", "-m", "Late"));

        await _main.UpdateAll.RunAsync(_tab);

        Assert.Equal("Update all failed", _tab.Progress.Title);
        Assert.Contains("main  failed, the branch changed after the check\n", _tab.Progress.Log);
        Assert.Equal(before, Sha("main^"));
    });

    [Fact]
    public Task QuestionOfATabThatIsNotActive_ChangesNothing() => UiThread.Run(async () =>
    {
        var before = RebaseUpstream();
        await OpenAsync();
        _main.ActiveTab = null;

        await _main.UpdateAll.RunAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        Assert.Equal(before, Sha("main"));
        Assert.StartsWith("Update all cancelled in ", _main.StatusMessage);
    });

    [Fact]
    public Task StopWithAnOlderRebase_DoesNotOfferToAbortIt() => UiThread.Run(async () =>
    {
        _repo.Run("switch", "--quiet", "-c", "work");
        _repo.WriteFile("file.txt", "work");
        _repo.Commit("Work");
        _repo.Run("switch", "--quiet", "main");
        _repo.WriteFile("file.txt", "main");
        _repo.Commit("Main");
        _repo.Run("switch", "--quiet", "work");
        Assert.ThrowsAny<Exception>(() => _repo.Run("rebase", "main"));
        await OpenAsync();
        await _tab.RefreshStatusAsync();
        Assert.True(_tab.CanAbortOperation);
        var starts = 0;
        _tab.Progress.PropertyChanged += (_, e) =>
        {
            // The first run is the fetch.
            if (e.PropertyName == nameof(TabProgress.IsRunning) && _tab.Progress.IsRunning && ++starts == 2)
            {
                _ui.Post(_tab.Progress.RequestStop);
            }
        };

        await _main.UpdateAll.RunAsync(_tab);

        Assert.Equal(2, starts);
        Assert.True(_tab.Progress.StopRequested);
        Assert.Empty(_dialogs.Shown);
        Assert.True(_tab.CanAbortOperation);
    });

    [Fact]
    public Task FetchAll_AsksNothingAndMovesNoBranch() => UiThread.Run(async () =>
    {
        var target = PushCommit("remote.txt");
        var before = Sha("main");
        await OpenAsync();

        await _main.Fetch.RunAllAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        Assert.Equal((before, target), (Sha("main"), Sha("origin/main")));
    });

    private async Task OpenAsync()
    {
        _main = TestMainViewModel.Create(new SettingsStore(Path.Combine(_folder, "settings.json")), _ui, _dialogs);
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        // Becoming the active tab turns the watcher on again; these tests drive refreshes themselves.
        _tab.SetRefreshMode(RefreshMode.Paused);
    }

    private string PushCommit(string file)
    {
        _other.WriteFile(file, file);
        _other.Commit($"Add {file}");
        _other.Run("push", "--quiet", "origin", "main");
        return _other.Run("rev-parse", "HEAD").StandardOutput.Trim();
    }

    /// <returns>The local commit. The remote has a copy of it on top of a new commit.</returns>
    private string RebaseUpstream()
    {
        var pushed = PushCommit("copied.txt");
        _repo.Run("pull", "--quiet", "--ff-only");
        _other.Run("reset", "--quiet", "--hard", "HEAD^");
        _other.WriteFile("base.txt", "base");
        _other.Commit("New base");
        _other.Run("cherry-pick", pushed);
        _other.Run("push", "--quiet", "--force", "origin", "main");
        return pushed;
    }

    private string Sha(string revision) => _repo.Run("rev-parse", revision).StandardOutput.Trim();
}
