using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class PullFlowGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly TempRepo _other = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-pull-").FullName;
    private readonly string _remotePath;
    private readonly SettingsStore _store;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public PullFlowGitTests()
    {
        _remotePath = RemoteTestHelpers.CreateBareRemote();
        _store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        RemoteTestHelpers.SeedRemote(_repo, _other, _remotePath);
    }

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
        _other.Dispose();
        RemoteTestHelpers.DeleteDirectory(_remotePath);
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public Task CancelledDialog_PullsNothingAndSavesNothing() => UiThread.Run(async () =>
    {
        PushRemoteCommit();
        _repo.Run("fetch", "--quiet");
        await OpenAsync();
        var settings = ReadSettings();
        var head = Head(_repo);
        _dialogs.Answer(null);

        await _main.Pull.RunAsync(_tab);

        var request = Assert.IsType<PullDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(
            ("main", "origin/main", "origin", (string?)null, PullStrategy.FastForwardOnly, (int?)1),
            (request.LocalBranch, request.Upstream, request.SelectedRemote, request.SelectedRemoteBranch, request.InitialStrategy, request.Behind));
        Assert.Equal(["main"], request.RemoteBranches);
        Assert.Equal(["main"], await request.LoadRemoteBranches("origin"));
        Assert.Equal(head, Head(_repo));
        Assert.Equal(settings, ReadSettings());
        Assert.Equal(string.Empty, _tab.Progress.Title);
    });

    [Theory]
    [InlineData("pull.rebase=true", PullStrategy.Rebase)]
    [InlineData("pull.rebase=false", PullStrategy.Merge)]
    [InlineData("pull.ff=false", PullStrategy.Merge)]
    [InlineData("pull.rebase=true;branch.main.rebase=false", PullStrategy.Merge)]
    [InlineData("pull.rebase=false;branch.main.rebase=merges", PullStrategy.Rebase)]
    [InlineData("pull.rebase=true;pull.ff=only", PullStrategy.FastForwardOnly)]
    public Task Dialog_PreselectsTheModeOfTheGitSettings(string settings, PullStrategy expected) => UiThread.Run(async () =>
    {
        foreach (var setting in settings.Split(';'))
        {
            var pair = setting.Split('=');
            _repo.Run("config", pair[0], pair[1]);
        }

        await OpenAsync();
        _dialogs.Answer(null);

        await _main.Pull.RunAsync(_tab);

        Assert.Equal(expected, Assert.IsType<PullDialogRequest>(Assert.Single(_dialogs.Shown)).InitialStrategy);
    });

    [Fact]
    public Task RebaseFromTheGitSettings_IsNotSavedAsTheChoiceForOtherRepositories() => UiThread.Run(async () =>
    {
        PushRemoteCommit();
        _repo.Run("config", "pull.rebase", "true");
        await OpenAsync();
        _dialogs.Answer(new PullDialogResult(
            "origin", "main", CommitMerged: true, IncludeMessages: false, NoFastForward: false, Rebase: true, FastForwardOnly: false));

        await _main.Pull.RunAsync(_tab);

        Assert.False(_store.Load().Pull.Rebase);
    });

    [Theory]
    [InlineData(false, ProgressKind.Local)]
    [InlineData(true, ProgressKind.Rewrite)]
    public Task ConfirmedDialog_PullsAndSavesTheChoice(bool rebase, ProgressKind kind) => UiThread.Run(async () =>
    {
        PushRemoteCommit();
        await OpenAsync();
        _dialogs.Answer(new PullDialogResult(
            "origin", "main", CommitMerged: false, IncludeMessages: true, NoFastForward: false, Rebase: rebase, FastForwardOnly: false));

        await _main.Pull.RunAsync(_tab);

        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "remote.txt")));
        Assert.Equal(kind, _tab.Progress.Kind);
        var pull = _store.Load().Pull;
        Assert.Equal(("origin", false, true, false, rebase), (pull.Remote, pull.CommitMerged, pull.IncludeMessages, pull.NoFastForward, pull.Rebase));
    });

    [Fact]
    public Task RemoteBranchFromTheMenu_IsSelectedEvenWithNoTrackingRef() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _dialogs.Answer(null);

        await _main.Pull.RunAsync(_tab, "origin/new");

        var request = Assert.IsType<PullDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(("origin", "new", (int?)null), (request.SelectedRemote, request.SelectedRemoteBranch, request.Behind));
        Assert.Equal(["main", "new"], request.RemoteBranches);
        Assert.Equal(["main", "new"], await request.ReadKnownBranches("origin"));
    });

    [Theory]
    [InlineData("gone/main", "The selected branch has no configured remote.")]
    [InlineData(null, "No remote repository configured.")]
    public Task UnusableRemote_ShowsTheError(string? remoteBranch, string message) => UiThread.Run(async () =>
    {
        if (remoteBranch is null)
        {
            _repo.Run("remote", "remove", "origin");
        }

        await OpenAsync();
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Pull.RunAsync(_tab, remoteBranch);

        Assert.Equal([new ShownError("Pull", message)], _dialogs.Shown);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TabThatIsNotActiveAfterTheRead_OpensNoDialog(bool hasRemote) => UiThread.Run(async () =>
    {
        if (!hasRemote)
        {
            _repo.Run("remote", "remove", "origin");
        }

        await OpenAsync();
        _main.ActiveTab = null;

        await Assert.ThrowsAsync<OperationCanceledException>(() => _main.Pull.RunAsync(_tab));

        Assert.Empty(_dialogs.Shown);
    });

    [Fact]
    public Task Upstream_IgnoresTheLastRebaseChoice() => UiThread.Run(async () =>
    {
        PushRemoteCommit();
        CommitLocal();
        await OpenAsync();
        _main.PullRebase = true;
        var head = Head(_repo);

        await _main.Pull.RunUpstreamAsync(_tab);

        Assert.Equal(head, Head(_repo));
        Assert.Equal("Pull failed", _tab.Progress.Title);
        Assert.Equal(ProgressKind.Local, _tab.Progress.Kind);
        Assert.Empty(_dialogs.Shown);
    });

    [Theory]
    [InlineData("merge", ProgressKind.Local, 2)]
    [InlineData("rebase", ProgressKind.Rewrite, 1)]
    public Task Upstream_UsesTheSettingOfTheRepository(string behavior, ProgressKind kind, int parents) => UiThread.Run(async () =>
    {
        PushRemoteCommit();
        CommitLocal();
        _store.Save(new Settings
        {
            Repositories = new() { [_repo.RepoPath] = new Settings.RepositorySettings { PullBehavior = behavior } },
        });
        await OpenAsync();

        await _main.Pull.RunUpstreamAsync(_tab);

        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "remote.txt")));
        Assert.Equal(kind, _tab.Progress.Kind);
        Assert.Equal(parents, _repo.Run("rev-list", "--parents", "-n", "1", "HEAD").StandardOutput.Trim().Split(' ').Length - 1);
    });

    [Theory]
    [InlineData("pull.rebase", "true", ProgressKind.Rewrite, 1)]
    [InlineData("branch.main.rebase", "true", ProgressKind.Rewrite, 1)]
    [InlineData("pull.rebase", "false", ProgressKind.Local, 2)]
    public Task Upstream_UsesTheGitSettings(string key, string value, ProgressKind kind, int parents) => UiThread.Run(async () =>
    {
        PushRemoteCommit();
        CommitLocal();
        _repo.Run("config", key, value);
        await OpenAsync();

        await _main.Pull.RunUpstreamAsync(_tab);

        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "remote.txt")));
        Assert.Equal(kind, _tab.Progress.Kind);
        Assert.Equal(parents, _repo.Run("rev-list", "--parents", "-n", "1", "HEAD").StandardOutput.Trim().Split(' ').Length - 1);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task RewrittenUpstream_CancelChangesNothing(bool fromDialog, bool fetched) => UiThread.Run(async () =>
    {
        RewrittenUpstream.Create(_repo, _other, fetch: fetched);
        await OpenAsync();
        var settings = ReadSettings();
        var refs = Refs();
        if (fromDialog)
        {
            _dialogs.Answer(Choice(noFastForward: true));
        }

        _dialogs.Answer(false);

        await PullAsync(fromDialog);

        var question = Assert.IsType<ConfirmRequest>(_dialogs.Shown[^1]);
        Assert.Equal(("Rebase", true), (question.ConfirmText, question.Dangerous));
        Assert.Empty(question.Items!);
        Assert.Equal(refs, Refs());
        Assert.Equal(string.Empty, _repo.Run("status", "--porcelain").StandardOutput);
        Assert.Equal(settings, ReadSettings());
        Assert.False(_main.PullNoFastForward);
        Assert.False(_tab.Progress.IsVisible);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task RewrittenUpstream_RebaseRemovesOnlyTheListedCommitsAndKeepsABackup(bool fromDialog, bool fetched) => UiThread.Run(async () =>
    {
        RewrittenUpstream.Create(_repo, _other, dropSecond: true, fetched);
        await OpenAsync();
        var head = Head(_repo);
        if (fromDialog)
        {
            _dialogs.Answer(Choice(noFastForward: true));
        }

        _dialogs.Answer(true);

        await PullAsync(fromDialog);

        var question = Assert.IsType<ConfirmRequest>(_dialogs.Shown[^1]);
        Assert.EndsWith(" Add b", Assert.Single(question.Items!));
        Assert.Equal(
            ["Add c", RewrittenUpstream.Reworded, "Base commit"],
            _repo.Run("log", "--format=%s").StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Assert.Equal(head, _repo.Run("for-each-ref", "--format=%(objectname)", "refs/woodpile/backup").StandardOutput.Trim());
        Assert.Equal(ProgressKind.Rewrite, _tab.Progress.Kind);
        Assert.False(_store.Load().Pull.Rebase);
        Assert.Equal(fromDialog, _store.Load().Pull.NoFastForward);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SecondForcePush_WhileTheQuestionIsOpen_StopsTheRebase(bool fromDialog) => UiThread.Run(async () =>
    {
        RewrittenUpstream.Create(_repo, _other);
        await OpenAsync();
        var head = Head(_repo);
        if (fromDialog)
        {
            _dialogs.Answer(Choice());
        }

        _dialogs.Answer(true, () =>
        {
            _other.Run("reset", "--quiet", "--hard", "HEAD~1");
            RewrittenUpstream.Commit(_other, "other");
            _other.Run("push", "--quiet", "--force", "origin", "main");
        });

        await PullAsync(fromDialog);

        Assert.Equal("The upstream was rewritten again. Fetch and pull again.", _tab.Progress.Error);
        Assert.Equal(head, Head(_repo));
        Assert.Equal(string.Empty, _repo.Run("for-each-ref", "refs/woodpile/backup").StandardOutput);
    });

    [Fact]
    public Task UpstreamThatMovedForward_WhileTheQuestionIsOpen_IsRebasedOnto() => UiThread.Run(async () =>
    {
        RewrittenUpstream.Create(_repo, _other);
        await OpenAsync();
        _dialogs.Answer(true, () =>
        {
            RewrittenUpstream.Commit(_other, "other");
            _other.Run("push", "--quiet", "origin", "main");
        });

        await _main.Pull.RunUpstreamAsync(_tab);

        Assert.Null(_tab.Progress.Error);
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "other.txt")));
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "c.txt")));
    });

    [Fact]
    public Task RewrittenUpstream_RebaseMovesNoOtherBranch() => UiThread.Run(async () =>
    {
        _repo.Run("config", "rebase.updateRefs", "true");
        RewrittenUpstream.Create(_repo, _other);
        _repo.Branch("kept");
        var kept = Head(_repo);
        RewrittenUpstream.Commit(_repo, "d");
        await OpenAsync();
        _dialogs.Answer(true);

        await _main.Pull.RunUpstreamAsync(_tab);

        Assert.Contains("Other branches are not moved", Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown)).Detail, StringComparison.Ordinal);
        Assert.Null(_tab.Progress.Error);
        Assert.Equal(kept, _repo.Run("rev-parse", "kept").StandardOutput.Trim());
    });

    [Fact]
    public Task RewrittenUpstream_WithAMergeOfItsOwnChanges_AsksOnce() => UiThread.Run(async () =>
    {
        _repo.Run("config", "rebase.rebaseMerges", "true");
        RewrittenUpstream.Create(_repo, _other, fetch: false);
        _repo.Run("switch", "--quiet", "-c", "side");
        RewrittenUpstream.Commit(_repo, "side");
        _repo.Run("switch", "--quiet", "main");
        _repo.Run("merge", "--quiet", "--no-ff", "--no-commit", "side");
        _repo.WriteFile("own.txt", "own");
        _repo.Run("add", "own.txt");
        _repo.Run("commit", "--quiet", "-m", "Merge side");
        await OpenAsync();
        _dialogs.Answer(true);

        await _main.Pull.RunUpstreamAsync(_tab);

        var question = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
        Assert.EndsWith(" Merge side", Assert.Single(question.Items!));
        Assert.Null(_tab.Progress.Error);
    });

    [Fact]
    public Task RewrittenUpstream_WithRebaseChosen_AsksNothing() => UiThread.Run(async () =>
    {
        RewrittenUpstream.Create(_repo, _other);
        await OpenAsync();
        _dialogs.Answer(Choice(rebase: true));

        await _main.Pull.RunAsync(_tab);

        Assert.IsType<PullDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(ProgressKind.Rewrite, _tab.Progress.Kind);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task PullRebase_ThatRemovesACommit_CancelChangesNothing(bool fromDialog, bool fetched) => UiThread.Run(async () =>
    {
        RewrittenUpstream.Create(_repo, _other, dropSecond: true, fetched);
        await OpenRebaseAsync();
        var settings = ReadSettings();
        var head = Head(_repo);
        if (fromDialog)
        {
            _dialogs.Answer(Choice(rebase: true));
        }

        _dialogs.Answer(false);

        await PullAsync(fromDialog);

        var question = Assert.IsType<ConfirmRequest>(_dialogs.Shown[^1]);
        Assert.Equal(("Rebase removes commits", "Rebase", true), (question.Title, question.ConfirmText, question.Dangerous));
        Assert.EndsWith(" Add b", Assert.Single(question.Items!));
        Assert.Equal(head, Head(_repo));
        Assert.Equal(string.Empty, _repo.Run("status", "--porcelain").StandardOutput);
        Assert.Equal(string.Empty, _repo.Run("for-each-ref", "refs/woodpile/backup").StandardOutput);
        Assert.Equal(settings, ReadSettings());
        Assert.False(_tab.Progress.IsVisible);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PullRebase_ConfirmedLoss_RebasesAndKeepsABackup(bool fromDialog) => UiThread.Run(async () =>
    {
        RewrittenUpstream.Create(_repo, _other, dropSecond: true, fetch: false);
        await OpenRebaseAsync();
        var head = Head(_repo);
        if (fromDialog)
        {
            _dialogs.Answer(Choice(rebase: true));
        }

        _dialogs.Answer(true);

        await PullAsync(fromDialog);

        Assert.Null(_tab.Progress.Error);
        Assert.Equal(
            ["Add c", RewrittenUpstream.Reworded, "Base commit"],
            _repo.Run("log", "--format=%s").StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Assert.Equal(head, _repo.Run("for-each-ref", "--format=%(objectname)", "refs/woodpile/backup").StandardOutput.Trim());
        Assert.Equal(fromDialog, _store.Load().Pull.Rebase);
    });

    [Fact]
    public Task PullRebase_SecondForcePush_WhileTheQuestionIsOpen_Stops() => UiThread.Run(async () =>
    {
        RewrittenUpstream.Create(_repo, _other, dropSecond: true, fetch: false);
        await OpenRebaseAsync();
        var head = Head(_repo);
        _dialogs.Answer(true, () =>
        {
            _other.Run("reset", "--quiet", "--hard", "HEAD~1");
            RewrittenUpstream.Commit(_other, "other");
            _other.Run("push", "--quiet", "--force", "origin", "main");
        });

        await _main.Pull.RunUpstreamAsync(_tab);

        Assert.Equal("The upstream was rewritten again. Fetch and pull again.", _tab.Progress.Error);
        Assert.Equal(head, Head(_repo));
    });

    [Fact]
    public Task PullRebase_RewriteThatKeepsEveryCommit_AsksNothing() => UiThread.Run(async () =>
    {
        RewrittenUpstream.Create(_repo, _other, dropSecond: false, fetch: false);
        await OpenRebaseAsync();

        await _main.Pull.RunUpstreamAsync(_tab);

        Assert.Null(_tab.Progress.Error);
        Assert.Empty(_dialogs.Shown);
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "c.txt")));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PullRebase_LossQuestion_SaysThatNoOtherBranchMoves_OnlyWithUpdateRefs(bool updateRefs) => UiThread.Run(async () =>
    {
        _repo.Run("config", "rebase.updateRefs", updateRefs ? "true" : "false");
        RewrittenUpstream.Create(_repo, _other, dropSecond: true, fetch: false);
        _repo.Branch("stacked");
        var stacked = Head(_repo);
        RewrittenUpstream.Commit(_repo, "d");
        await OpenRebaseAsync();
        _dialogs.Answer(true);

        await _main.Pull.RunUpstreamAsync(_tab);

        var question = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(updateRefs, question.Detail!.Contains("Other branches are not moved", StringComparison.Ordinal));
        Assert.Null(_tab.Progress.Error);
        Assert.Equal(stacked, _repo.Run("rev-parse", "stacked").StandardOutput.Trim());
    });

    [Fact]
    public Task PullRebase_TabLeftBeforeTheLossQuestion_SaysWhyThePullStopped() => UiThread.Run(async () =>
    {
        RewrittenUpstream.Create(_repo, _other, dropSecond: true, fetch: false);
        await OpenRebaseAsync();
        var head = Head(_repo);
        _tab.Progress.PropertyChanged += (_, _) =>
        {
            if (_tab.Progress.IsVisible)
            {
                _main.ActiveTab = null;
            }
        };

        await _main.Pull.RunUpstreamAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        Assert.Equal(head, Head(_repo));
        Assert.Contains("Rebase removes commits", _main.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(_tab.Title, _main.StatusMessage, StringComparison.Ordinal);
    });

    [Fact]
    public Task FailedRewriteCheck_DoesNotStopThePull() => UiThread.Run(async () =>
    {
        RewrittenUpstream.Create(_repo, _other);
        _repo.Run("config", "diff.orderFile", "no-such-file");
        await OpenAsync();

        await _main.Pull.RunUpstreamAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        Assert.Equal("Pull failed", _tab.Progress.Title);
    });

    private Task OpenRebaseAsync()
    {
        _store.Save(new Settings
        {
            Repositories = new() { [_repo.RepoPath] = new Settings.RepositorySettings { PullBehavior = "rebase" } },
        });
        return OpenAsync();
    }

    private Task PullAsync(bool fromDialog) => fromDialog ? _main.Pull.RunAsync(_tab) : _main.Pull.RunUpstreamAsync(_tab);

    private static PullDialogResult Choice(bool noFastForward = false, bool rebase = false) =>
        new("origin", "main", CommitMerged: true, IncludeMessages: false, noFastForward, rebase, FastForwardOnly: false);

    // Without the remote-tracking refs: the fetch of a pull moves them also when the user then cancels.
    private string Refs() => string.Join('\n', _repo.Run("for-each-ref").StandardOutput.Split('\n').Where(line => !line.Contains("\trefs/remotes/", StringComparison.Ordinal))) + Head(_repo);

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

    private void PushRemoteCommit()
    {
        _other.WriteFile("remote.txt", "remote");
        _other.Commit("Remote commit");
        _other.Run("push", "--quiet", "origin", "main");
    }

    private void CommitLocal()
    {
        _repo.WriteFile("local.txt", "local");
        _repo.Commit("Local commit");
    }

    private static string Head(TempRepo repo) => repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

    private string ReadSettings() => File.ReadAllText(_store.SettingsPath);
}
