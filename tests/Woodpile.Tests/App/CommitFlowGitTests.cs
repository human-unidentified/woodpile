using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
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
    public Task StagedChange_IsCommittedAndAsksForAPushOnlyWhenChosen(bool push) => UiThread.Run(async () =>
    {
        await OpenAsync();
        _repo.Run("remote", "add", "origin", _remotePath);
        _repo.Run("push", "--quiet", "-u", "origin", "main");
        await StageAsync("a.txt", "second");
        _main.PushAfterCommit = push;

        Assert.Equal(push, await _main.Commits.RunAsync(_tab));

        Assert.Equal("Change", Log(_repo.RepoPath, "HEAD"));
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

        Assert.False(await _main.Commits.RunAsync(_tab));

        Assert.Equal("Add a file", Log(_repo.RepoPath, "HEAD"));
        Assert.Equal("Commit failed", _tab.Progress.Title);
    });

    [Fact]
    public Task CancelledCheck_CommitsNothingAndSavesNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _repo.Run("remote", "add", "origin", _remotePath);
        _repo.Run("push", "--quiet", "-u", "origin", "main");
        await StageAsync(".env", "A=1");
        _main.PushAfterCommit = true;
        _main.PersistPreferences();
        var settings = File.ReadAllText(_store.SettingsPath);
        _dialogs.Answer(null);

        Assert.False(await _main.Commits.RunAsync(_tab));

        Assert.Equal(".env", Assert.Single(Report(0).Findings).Path);
        Assert.Equal("Add a file", Log(_repo.RepoPath, "HEAD"));
        Assert.Equal("A  .env", _repo.Run("status", "--porcelain").StandardOutput.Trim());
        Assert.Equal("Change", _tab.CommitMessage);
        Assert.Equal(settings, File.ReadAllText(_store.SettingsPath));
        Assert.False(_tab.Progress.IsRunning);
    });

    [Fact]
    public Task CommitAnyway_CommitsAndRemembersNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await StageAsync(".env", "A=1");
        _dialogs.Answer(new CommitGuardDialogResult(Allow: null));

        await _main.Commits.RunAsync(_tab);

        Assert.Equal("Change", Log(_repo.RepoPath, "HEAD"));
        Assert.Single(_dialogs.Shown);
        Assert.Empty(_main.GetRepositorySettings(_tab.RepoPath).AllowedGuardFingerprints);
    });

    [Fact]
    public Task SecondCommitWhileTheDialogIsOpen_DoesNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await StageAsync(".env", "A=1");
        _dialogs.AnswerAsync(null, async () => Assert.False(await _main.Commits.RunAsync(_tab)));
        // A second question would take this answer and commit.
        _dialogs.Answer(new CommitGuardDialogResult(Allow: null));

        await _main.Commits.RunAsync(_tab);

        Assert.Single(_dialogs.Shown);
        Assert.Equal("Add a file", Log(_repo.RepoPath, "HEAD"));
    });

    [Fact]
    public Task StagedChangeWhileTheDialogIsOpen_IsCheckedAgain() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await StageAsync(".env", "A=1");
        _dialogs.Answer(new CommitGuardDialogResult(Allow: null), () =>
        {
            _repo.WriteFile(".env.local", "B=2");
            _repo.Run("add", "-A");
        });
        _dialogs.Answer(null);

        await _main.Commits.RunAsync(_tab);

        Assert.Equal(2, Report(1).Findings.Count);
        Assert.Equal("Add a file", Log(_repo.RepoPath, "HEAD"));
    });

    [Fact]
    public Task DoNotWarnAgain_ShowsTheRestAndThenCommits() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await StageAsync(".env", "A=1");
        await StageAsync(".env.local", "B=2");
        _dialogs.Answer(null);

        await _main.Commits.RunAsync(_tab);

        var findings = Report(0).Findings;
        _dialogs.Answer(new CommitGuardDialogResult(findings[0]));
        _dialogs.Answer(new CommitGuardDialogResult(findings[1]));

        await _main.Commits.RunAsync(_tab);

        Assert.Equal(".env.local", Assert.Single(Report(2).Findings).Path);
        Assert.Equal("Change", Log(_repo.RepoPath, "HEAD"));
        var saved = Assert.Single(_store.Load().Repositories.Values).AllowedGuardFingerprints;
        Assert.Equal(findings.Select(finding => finding.Fingerprint), saved);
    });

    [Fact]
    public Task FailedCheck_AsksAndCanStillCommit() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await StageAsync("a.txt", "second");
        // A MERGE_HEAD with no commit stops the check. The user removes it and commits with no check.
        var mergeHead = Path.Combine(_repo.RepoPath, ".git", "MERGE_HEAD");
        File.WriteAllText(mergeHead, new string('1', 40) + "\n");
        _dialogs.Answer(new CommitGuardDialogResult(Allow: null), () => File.Delete(mergeHead));

        await _main.Commits.RunAsync(_tab);

        Assert.Null(Report(0).Staged);
        Assert.Equal("Change", Log(_repo.RepoPath, "HEAD"));
    });

    [Fact]
    public Task TabSwitchDuringTheCheck_SaysThatNothingWasCommitted() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await StageAsync(".env", "A=1");
        _tab.Progress.PropertyChanged += (_, _) =>
        {
            if (_tab.Progress.Detail == "Checking staged changes")
            {
                _main.ActiveTab = null;
            }
        };

        await _main.Commits.RunAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        Assert.Equal("Add a file", Log(_repo.RepoPath, "HEAD"));
        Assert.Equal(
            $"Nothing was committed in {_tab.Title}: the check found items to review. Commit again.",
            _main.StatusMessage);
    });

    private CommitGuardReport Report(int index) => Assert.IsType<CommitGuardDialogRequest>(_dialogs.Shown[index]).Report;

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
