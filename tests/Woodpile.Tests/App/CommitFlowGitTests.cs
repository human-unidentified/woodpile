using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class CommitFlowGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-commit-").FullName;
    private readonly string _remotePath = RemoteTestHelpers.CreateBareRemote();
    private readonly SettingsStore _store;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public CommitFlowGitTests()
    {
        _store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        SharedStart.CopyTo(_repo, nameof(CommitFlowGitTests), repo =>
        {
            repo.WriteFile("a.txt", "first");
            repo.Commit("Add a file");
        });
    }

    public void Dispose()
    {
        _tab.Dispose();
        _repo.Dispose();
        RemoteTestHelpers.DeleteDirectory(_remotePath);
        TestDirectory.Delete(_folder);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task StagedChange_IsCommittedAndPushedOnlyWhenChosen(bool push) => UiThread.Run(async () =>
    {
        await OpenAsync();
        _repo.Run("remote", "add", "origin", _remotePath);
        _repo.Run("push", "--quiet", "-u", "origin", "main");
        await StageAsync("a.txt", "second");
        _main.PushAfterCommit = push;

        await _main.Commits.RunAsync(_tab);

        Assert.Equal("Change", Log(_repo.RepoPath, "HEAD"));
        Assert.Equal(push ? "Change" : "Add a file", Log(_remotePath, "main"));
        Assert.Empty(_dialogs.Shown);
    });

    [Fact]
    public Task NothingStaged_RunsNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _tab.CommitMessage = "Change";

        await _main.Commits.RunAsync(_tab);

        Assert.Equal("Add a file", Log(_repo.RepoPath, "HEAD"));
        Assert.Equal(string.Empty, _tab.Progress.Title);
    });

    [Fact]
    public Task FailedCommit_DoesNotPush() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _repo.Run("remote", "add", "origin", _remotePath);
        _repo.Run("push", "--quiet", "-u", "origin", "main");
        _repo.WriteFile(".git/hooks/pre-commit", "#!/bin/sh\nexit 1\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(Path.Combine(_repo.RepoPath, ".git", "hooks", "pre-commit"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        await StageAsync("a.txt", "second");
        _main.PushAfterCommit = true;

        await _main.Commits.RunAsync(_tab);

        Assert.Equal("Add a file", Log(_repo.RepoPath, "HEAD"));
        Assert.Equal("Commit failed", _tab.Progress.Title);
    });

    private async Task OpenAsync()
    {
        _main = TestMainViewModel.Create(_store, _ui, _dialogs);
        _main.PersistPreferences();
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        _tab.SetRefreshMode(RefreshMode.Paused);
    }

    private async Task StageAsync(string path, string content)
    {
        _repo.WriteFile(path, content);
        _repo.Run("add", "--", path);
        await _tab.RefreshStatusAsync();
        await _tab.RefreshInfoAsync();
        _tab.CommitMessage = "Change";
    }

    private string Log(string repository, string revision) =>
        _repo.Run("-C", repository, "log", "-1", "--format=%s", revision).StandardOutput.Trim();
}
