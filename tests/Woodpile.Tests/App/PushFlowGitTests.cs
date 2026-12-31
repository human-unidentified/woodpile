using System.Text.RegularExpressions;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class PushFlowGitTests : IDisposable
{
    // Not "origin", the default of the settings, so a saved remote is visible.
    private const string Remote = "team/backup";

    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-push-").FullName;
    private readonly string _remotePath;
    private readonly SettingsStore _store;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public PushFlowGitTests()
    {
        _remotePath = RemoteTestHelpers.CreateBareRemote();
        _store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        SharedStart.CopyTo(_repo, nameof(PushFlowGitTests), repo =>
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

    private async Task OpenAsync()
    {
        _main = TestMainViewModel.Create(_store, _ui, _dialogs);
        _main.PersistPreferences();
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        // Becoming the active tab turns the watcher on again; these tests drive refreshes themselves.
        _tab.SetRefreshMode(RefreshMode.Paused);
    }

    [Fact]
    public Task CancelledDialog_PushesNothingAndSavesNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();

        await AddRemoteAsync();
        var settings = ReadSettings();
        _dialogs.Answer(null);

        await _main.Push.RunAsync(_tab, "main");

        var request = Assert.IsType<PushDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal([Remote], request.Remotes.Select(remote => remote.Name));
        Assert.Equal(
            ("main", "main", Remote, true, false, (int?)null),
            (request.LocalBranch, request.RemoteBranch, request.SelectedRemote, request.Track, request.PushAllTags, request.Ahead));
        AssertNothingPushed();
        Assert.Equal(settings, ReadSettings());
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TabThatIsNotActiveAfterTheRead_OpensNoDialog(bool hasRemote) => UiThread.Run(async () =>
    {
        await OpenAsync();

        if (hasRemote)
        {
            await AddRemoteAsync();
        }

        _main.ActiveTab = null;

        await Assert.ThrowsAsync<OperationCanceledException>(() => _main.Push.RunAsync(_tab, "main"));

        Assert.Empty(_dialogs.Shown);
    });

    [Fact]
    public Task ForcePushThatIsNotConfirmed_PushesNothingAndSavesNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();

        await AddRemoteAsync();
        var settings = ReadSettings();
        _dialogs.Answer(new PushDialogResult(Remote, "main", "main", Track: false, PushAllTags: true, ForcePush: true));
        _dialogs.Answer(false);

        await _main.Push.RunAsync(_tab, "main");

        Assert.Equal(
            new ConfirmRequest(
                "Force push",
                "Force push 'main' to 'team/backup'?",
                "Commits on the remote that you do not have locally are lost.",
                "Force push",
                Dangerous: true),
            _dialogs.Shown[1]);
        AssertNothingPushed();
        Assert.Equal(settings, ReadSettings());
        Assert.Equal(("origin", true, false), (_main.PushRemote, _main.PushTrack, _main.PushAllTags));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ConfirmedPush_PutsTheBranchOnTheRemoteAndSavesTheChoice(bool force) => UiThread.Run(async () =>
    {
        await OpenAsync();

        await AddRemoteAsync();
        _repo.Run("tag", "v1");
        _dialogs.Answer(new PushDialogResult(Remote, "main", "published", Track: false, PushAllTags: true, ForcePush: force));
        if (force)
        {
            _dialogs.Answer(true);
        }

        await _main.Push.RunAsync(_tab, "main");

        Assert.Equal(["refs/heads/published", "refs/tags/v1"], RemoteRefs());
        Assert.Equal(ProgressKind.Network, _tab.Progress.Kind);
        var push = _store.Load().Push;
        Assert.Equal((Remote, false, true), (push.Remote, push.Track, push.AllTags));
        Assert.Equal(0, _dialogs.UnusedAnswers);
    });

    [Fact]
    public Task ConfirmedForcePush_ReplacesTheBranchOnTheRemote() => UiThread.Run(async () =>
    {
        await OpenAsync();

        await AddRemoteAsync();
        _repo.Run("push", "--quiet", "-u", Remote, "main");
        _repo.Run("commit", "--quiet", "--amend", "-m", "Add the file again");
        await _tab.RefreshInfoAsync();
        _dialogs.Answer(new PushDialogResult(Remote, "main", "main", Track: true, PushAllTags: false, ForcePush: true));
        _dialogs.Answer(true);

        await _main.Push.RunAsync(_tab, "main");

        Assert.Equal(Sha(_repo.RepoPath, "HEAD"), Sha(_remotePath, "main"));
    });

    [Fact]
    public Task RejectedPush_ShowsTheTextOfGitOnce() => UiThread.Run(async () =>
    {
        await OpenAsync();

        await AddRemoteAsync();
        _repo.Run("push", "--quiet", "-u", Remote, "main");
        _repo.Run("commit", "--quiet", "--amend", "-m", "Add the file again");
        await _tab.RefreshInfoAsync();
        _dialogs.Answer(new PushDialogResult(Remote, "main", "main", Track: false, PushAllTags: false, ForcePush: false));

        await _main.Push.RunAsync(_tab, "main");

        Assert.Equal("Push failed", _tab.Progress.Title);
        Assert.Contains("[rejected]", _tab.Progress.Error);
        Assert.Equal(1, Regex.Count(_tab.Progress.Log, @"\[rejected\]"));
        Assert.Equal(1, Regex.Count(_tab.Progress.Log, "error: failed to push"));
    });

    [Fact]
    public Task ForCurrentBranch_ReadsTheStatusFirst() => UiThread.Run(async () =>
    {
        await OpenAsync();

        await AddRemoteAsync();
        // Another program switches the branch, and the tab does not know it yet.
        _repo.Run("switch", "--quiet", "-c", "topic");
        _dialogs.Answer(null);

        await _main.Push.RunForCurrentBranchAsync(_tab);

        Assert.Equal("topic", Assert.IsType<PushDialogRequest>(Assert.Single(_dialogs.Shown)).LocalBranch);
    });

    [Theory]
    [InlineData("main", 1)]
    [InlineData("topic", null)]
    public Task Dialog_ShowsTheCommitsAheadOnlyForTheCurrentBranch(string branch, int? ahead) => UiThread.Run(async () =>
    {
        await OpenAsync();

        await AddRemoteAsync();
        _repo.Run("push", "--quiet", "-u", Remote, "main");
        _repo.Branch("topic");
        CommitChange();
        await _tab.RefreshInfoAsync();
        _dialogs.Answer(null);

        await _main.Push.RunAsync(_tab, branch);

        Assert.Equal(ahead, Assert.IsType<PushDialogRequest>(Assert.Single(_dialogs.Shown)).Ahead);
    });

    [Fact]
    public Task NoRemote_ShowsTheError() => UiThread.Run(async () =>
    {
        await OpenAsync();

        _dialogs.Answer(FakeDialogs.Close);

        await _main.Push.RunAsync(_tab, "main");

        Assert.Equal([new ShownError("Push", "No remote repository configured.")], _dialogs.Shown);
    });

    [Fact]
    public Task ResultWithNoRemote_ShowsTheError() => UiThread.Run(async () =>
    {
        await OpenAsync();

        await AddRemoteAsync();
        _dialogs.Answer(new PushDialogResult(string.Empty, "main", "main", Track: true, PushAllTags: false, ForcePush: false));
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Push.RunAsync(_tab, "main");

        Assert.Equal(new ShownError("Push", "Choose a remote repository."), _dialogs.Shown[1]);
        AssertNothingPushed();
    });

    [Fact]
    public Task RemoteFromTheMenu_IsSelectedInTheDialog() => UiThread.Run(async () =>
    {
        await OpenAsync();

        await AddRemoteAsync();
        _repo.Run("remote", "add", "second", _remotePath);
        _dialogs.Answer(null);

        await _main.Push.RunAsync(_tab, "main", "second");

        Assert.Equal("second", Assert.IsType<PushDialogRequest>(Assert.Single(_dialogs.Shown)).SelectedRemote);
    });

    [Fact]
    public Task AfterCommit_PushesToTheUpstreamWithNoDialog() => UiThread.Run(async () =>
    {
        await OpenAsync();

        await AddRemoteAsync();
        _repo.Run("push", "--quiet", "-u", Remote, "main:published");
        CommitChange();
        await _tab.RefreshInfoAsync();

        await _main.Push.RunAfterCommitAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        Assert.Equal(["refs/heads/published"], RemoteRefs());
        Assert.Equal(Sha(_repo.RepoPath, "HEAD"), Sha(_remotePath, "published"));
        Assert.Equal(ProgressKind.Network, _tab.Progress.Kind);
    });

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public Task AfterCommit_UsesTheSavedTagAndTrackChoices(bool track, bool allTags) => UiThread.Run(async () =>
    {
        await OpenAsync();

        await AddRemoteAsync();
        _repo.Run("push", "--quiet", "-u", Remote, "main");
        _repo.Run("tag", "v1");
        CommitChange();
        await _tab.RefreshInfoAsync();
        _main.PushTrack = track;
        _main.PushAllTags = allTags;

        await _main.Push.RunAfterCommitAsync(_tab);

        Assert.Equal(allTags, RemoteRefs().Contains("refs/tags/v1"));
    });

    [Fact]
    public Task AfterCommit_WithADeletedUpstream_SaysThatNothingWasPushed() => UiThread.Run(async () =>
    {
        await OpenAsync();

        await AddRemoteAsync();
        _repo.Run("push", "--quiet", "-u", Remote, "main");
        _repo.Run("push", "--quiet", Remote, "main:other");
        _repo.Run("-C", _remotePath, "update-ref", "-d", "refs/heads/main");
        _repo.Run("fetch", "--quiet", "--prune", Remote);
        await _tab.RefreshInfoAsync();
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Push.RunAfterCommitAsync(_tab);

        var error = Assert.IsType<ShownError>(Assert.Single(_dialogs.Shown));
        Assert.Equal("Push", error.Title);
        Assert.Equal($"The commit is done, but it was not pushed. {_tab.PushAfterCommitTip}", error.Message);
        Assert.Equal(["refs/heads/other"], RemoteRefs());
    });

    private async Task AddRemoteAsync()
    {
        _repo.Run("remote", "add", Remote, _remotePath);
        await _tab.RefreshInfoAsync();
    }

    private void CommitChange()
    {
        _repo.WriteFile("a.txt", "second");
        _repo.Commit("Change the file");
    }

    private string Sha(string repository, string revision) =>
        _repo.Run("-C", repository, "rev-parse", revision).StandardOutput.Trim();

    private string ReadSettings() => File.ReadAllText(_store.SettingsPath);

    private string[] RemoteRefs() =>
        _repo.Run("-C", _remotePath, "for-each-ref", "--format=%(refname)").StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private void AssertNothingPushed()
    {
        Assert.Empty(RemoteRefs());
        // No operation started: the progress sheet never got a title.
        Assert.Equal(string.Empty, _tab.Progress.Title);
    }
}
