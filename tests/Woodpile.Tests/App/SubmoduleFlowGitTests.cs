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

    [Theory]
    [InlineData("checkout")]
    [InlineData("merge")]
    [InlineData("rebase")]
    public Task IgnoredFileThatTheUpdateWouldOverwrite_KeepsTheSubmodule(string update) => UiThread.Run(async () =>
    {
        PublishInChild("my.cfg", "theirs");
        _repo.Run("config", $"submodule.{SubmodulePath}.update", update);
        Ignore("my.cfg");
        _repo.WriteFile($"{SubmodulePath}/my.cfg", "mine");

        await UpdateAndExpectAsync("my.cfg");

        Assert.Equal("mine", Read("my.cfg"));
        Assert.Equal(_recorded, Head());
    });

    [Fact]
    public Task FilesInASubmoduleFolderWithoutGit_StayAsTheyAre() => UiThread.Run(async () =>
    {
        File.Delete(Path.Combine(_repo.RepoPath, SubmodulePath, ".git"));
        _repo.WriteFile($"{SubmodulePath}/child.txt", "mine");

        await UpdateAndExpectAsync($"files in {SubmodulePath} are in the way");

        Assert.Equal("mine", Read("child.txt"));
    });

    [Theory]
    [InlineData("merge")]
    [InlineData("rebase")]
    public Task AutostashThatWouldLoseFiles_KeepsTheSubmodule(string update) => UiThread.Run(async () =>
    {
        PublishInChild("new.txt", "new");
        _repo.Run("config", $"submodule.{SubmodulePath}.update", update);
        _repo.Run("-C", SubmodulePath, "config", $"{update}.autostash", "true");
        Ignore("*.ign");
        _repo.WriteFile($"{SubmodulePath}/staged", "staged");
        _repo.Run("-C", SubmodulePath, "add", "staged");
        File.Delete(Path.Combine(_repo.RepoPath, SubmodulePath, "staged"));
        _repo.WriteFile($"{SubmodulePath}/staged/mine.ign", "mine");

        await UpdateAndExpectAsync("staged/mine.ign");

        Assert.Equal("mine", Read("staged/mine.ign"));
        Assert.Equal(_recorded, Head());
    });

    [Fact]
    public Task MergeThatWouldLoseAnAssumeUnchangedEdit_KeepsTheSubmodule() => UiThread.Run(async () =>
    {
        PublishInChild("child.txt", "theirs");
        _repo.Run("config", $"submodule.{SubmodulePath}.update", "merge");
        CommitInSubmodule();
        _repo.Run("-C", SubmodulePath, "branch", "kept");
        _repo.Run("-C", SubmodulePath, "update-index", "--assume-unchanged", "child.txt");
        _repo.WriteFile($"{SubmodulePath}/child.txt", "my edit");

        await UpdateAndExpectAsync("assume-unchanged");

        Assert.Equal("my edit", Read("child.txt"));
    });

    [Theory]
    [InlineData("merge")]
    [InlineData("rebase")]
    public Task IgnoredFileInARenamedFolder_KeepsTheSubmodule(string update) => UiThread.Run(async () =>
    {
        PublishInChild("old/one.txt", "one\ntwo\nthree\n");
        await UpdateAndExpectAsync(null);
        _repo.Run("-C", SubmodulePath, "mv", "old", "new");
        CommitInSubmodule();
        _repo.Run("-C", SubmodulePath, "branch", "kept");
        PublishInChild("old/my.cfg", "theirs");
        _repo.Run("config", $"submodule.{SubmodulePath}.update", update);
        _repo.Run("-C", SubmodulePath, "config", "merge.directoryRenames", "true");
        Ignore("my.cfg");
        _repo.WriteFile($"{SubmodulePath}/new/my.cfg", "mine");

        await UpdateAndExpectAsync("new/my.cfg");

        Assert.Equal("mine", Read("new/my.cfg"));
    });

    [Fact]
    public Task KeptSubmodule_DoesNotStopTheOthers() => UiThread.Run(async () =>
    {
        _repo.Run("submodule", "--quiet", "add", _child.RepoPath, "libs/other");
        _repo.Run("submodule", "--quiet", "deinit", "--force", "libs/other");
        PublishInChild("my.cfg", "theirs");
        Ignore("my.cfg");
        _repo.WriteFile($"{SubmodulePath}/my.cfg", "mine");

        await UpdateAndExpectAsync("my.cfg");

        Assert.Equal("one", File.ReadAllText(Path.Combine(_repo.RepoPath, "libs", "other", "child.txt")));
    });

    [Fact]
    public Task NestedSubmoduleThatIsNew_IsInitialized() => UiThread.Run(async () =>
    {
        using var grandchild = CreateChild();
        _child.Run("submodule", "--quiet", "add", grandchild.RepoPath, "inner");
        PublishInChild("new.txt", "new");

        await UpdateAndExpectAsync(null);

        Assert.Equal("one", Read("inner/child.txt"));
    });

    [Fact]
    public Task MergeOfACommitThatTheSubmoduleHas_IsNoError() => UiThread.Run(async () =>
    {
        _repo.Run("config", $"submodule.{SubmodulePath}.update", "merge");
        var head = CommitInSubmodule();
        _repo.Run("-C", SubmodulePath, "branch", "kept");

        await UpdateAndExpectAsync(null);

        Assert.Equal(head, Head());
    });

    /// <summary>Commits the file in the child and stages that commit in the parent. The submodule stays where it is.</summary>
    private void PublishInChild(string path, string text)
    {
        _child.WriteFile(path, text);
        _child.Commit("Change " + path);
        var sha = _child.Run("rev-parse", "HEAD").StandardOutput.Trim();
        _repo.Run("update-index", "--cacheinfo", $"160000,{sha},{SubmodulePath}");
    }

    private void Ignore(string pattern)
    {
        var exclude = _repo.Run("-C", SubmodulePath, "rev-parse", "--path-format=absolute", "--git-path", "info/exclude").StandardOutput.Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(exclude)!);
        File.AppendAllText(exclude, pattern + "\n");
    }

    private string Read(string path) => File.ReadAllText(Path.Combine(_repo.RepoPath, SubmodulePath, path));

    /// <param name="error">A part of the error, or null when the update must succeed.</param>
    private async Task UpdateAndExpectAsync(string? error)
    {
        if (_main is null)
        {
            _repo.Run("-C", SubmodulePath, "config", "user.name", "Test");
            _repo.Run("-C", SubmodulePath, "config", "user.email", "test@example.com");
            await OpenAsync();
        }

        await _main!.Submodule.UpdateAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        if (error is null)
        {
            Assert.False(_tab.Progress.HasError, _tab.Progress.Error);
        }
        else
        {
            Assert.Contains(error, _tab.Progress.Error);
        }
    }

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
