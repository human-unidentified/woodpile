using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Running;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class OperationRunnerGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-runner-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly List<(string Context, Exception Exception)> _logged = [];
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;
    private OperationRunner _runner = null!;

    public OperationRunnerGitTests() =>
        SharedStart.CopyTo(_repo, nameof(OperationRunnerGitTests), repo =>
        {
            repo.WriteFile("a.txt", "first");
            repo.Commit("Add a file");
        });

    public void Dispose()
    {
        _tab.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    private async Task OpenTabAsync()
    {
        _main = TestMainViewModel.Create(new SettingsStore(Path.Combine(_folder, "settings.json")), _ui, _dialogs);
        _runner = new OperationRunner(_main, _dialogs, (context, exception) => _logged.Add((context, exception)));
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _main.Tabs.Add(_tab);
    }

    [Fact]
    public Task Run_Success_ClosesTheSheet() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        var error = await _runner.RunAsync(_tab, ProgressTitle.Push, Succeed);

        Assert.Null(error);
        Assert.False(_tab.Progress.IsVisible);
        Assert.False(_tab.Progress.IsRunning);
        Assert.Empty(_dialogs.Shown);
    });

    [Fact]
    public Task Run_Success_WithFullOutput_KeepsTheSheet() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        _main.ShowFullOutput = true;

        await _runner.RunAsync(_tab, ProgressTitle.Push, Succeed, detail: "to origin");

        Assert.True(_tab.Progress.IsVisible);
        Assert.Equal("Pushing", _tab.Progress.Title);
        Assert.Equal("to origin", _tab.Progress.Detail);
    });

    [Fact]
    public Task Run_Success_WithCloseOnSuccess_ClosesTheSheetWithFullOutput() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        _main.ShowFullOutput = true;

        await _runner.RunAsync(_tab, ProgressTitle.Push, Succeed, closeOnSuccess: true);

        Assert.False(_tab.Progress.IsVisible);
    });

    [Theory]
    [InlineData(false, "Operation cancelled.")]
    [InlineData(true, "Skipped.")]
    public Task RunSteps_Stop_SkipsTheNextStepsAndKeepsTheTitle(bool done, string expected) => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        var next = false;
        OperationStep[] steps =
        [
            new("First", _ => { _tab.Progress.RequestStop(); return Task.CompletedTask; }, Optional: false),
            new("Second", _ => { next = true; return Task.CompletedTask; }, Optional: false),
        ];

        var error = await _runner.RunStepsAsync(_tab, "Creating worktree", "feature", steps, () => done, "Skipped.");

        Assert.Equal(expected, error);
        Assert.False(next);
        Assert.Equal("Creating worktree", _tab.Progress.Title);
        Assert.Empty(_dialogs.Shown);
    });

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public Task RunSteps_FailedStep_IsAWarningOnlyWhenItIsOptionalAndTheChangeExists(bool done, bool runsNext) => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        var next = false;
        OperationStep[] steps =
        [
            new("First", _ => throw new InvalidOperationException("broken"), Optional: true),
            new("Second", _ => { next = true; return Task.CompletedTask; }, Optional: true),
        ];

        var error = await _runner.RunStepsAsync(_tab, "Creating worktree", "feature", steps, () => done, "Skipped.");

        Assert.Equal(runsNext, next);
        Assert.Contains("broken", error);
        Assert.Equal(runsNext, error!.StartsWith("First failed: ", StringComparison.Ordinal));
    });

    [Fact]
    public Task Run_GitError_ShowsTheTextOfGit() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        var error = await _runner.RunAsync(_tab, ProgressTitle.Push, (_, _) => throw GitError("  rejected\n"));

        Assert.Equal("rejected", error);
        Assert.Equal("Push failed", _tab.Progress.Title);
        Assert.Equal("rejected", _tab.Progress.Error);
        Assert.True(_tab.Progress.IsVisible);
        Assert.Empty(_logged);
    });

    [Fact]
    public Task Run_Cancelled_SaysSo() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        var error = await _runner.RunAsync(_tab, ProgressTitle.Fetch, (_, _) => throw new OperationCanceledException());

        Assert.Equal("Operation cancelled.", error);
        Assert.Equal("Fetch cancelled", _tab.Progress.Title);
        Assert.Empty(_logged);
    });

    [Fact]
    public Task Run_UnexpectedException_IsLogged() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        var thrown = new InvalidOperationException("broken");

        var error = await _runner.RunAsync(_tab, ProgressTitle.For("Checkout"), (_, _) => throw thrown);

        Assert.Equal("broken", error);
        Assert.Equal("Checkout failed", _tab.Progress.Title);
        Assert.Equal([("Checkout", (Exception)thrown)], _logged);
    });

    public static TheoryData<ProgressTitle, string, string> ProgressTitles => new()
    {
        { ProgressTitle.Push, "Push failed", "Push cancelled" },
        { ProgressTitle.Pull, "Pull failed", "Pull cancelled" },
        { ProgressTitle.Fetch, "Fetch failed", "Fetch cancelled" },
        { ProgressTitle.Commit, "Commit failed", "Commit cancelled" },
        { ProgressTitle.For("Abort"), "Abort failed", "Abort cancelled" },
        { ProgressTitle.For("Delete failed"), "Delete failed", "Delete cancelled" },
    };

    [Theory]
    [MemberData(nameof(ProgressTitles))]
    public Task Run_NamesTheResultInTheTitle(ProgressTitle title, string failed, string cancelled) => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        await _runner.RunAsync(_tab, title, (_, _) => Task.FromResult<string?>("no"));
        Assert.Equal(failed, _tab.Progress.Title);
        _tab.Progress.Dismiss();

        await _runner.RunAsync(_tab, title, (_, _) => throw new OperationCanceledException());
        Assert.Equal(cancelled, _tab.Progress.Title);
    });

    [Fact]
    public Task Run_WhileAnotherOperationRuns_DoesNotStart() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        var gate = new TaskCompletionSource<string?>();
        var first = _runner.RunAsync(_tab, ProgressTitle.Pull, (_, _) => gate.Task);
        var started = false;

        var error = await _runner.RunAsync(_tab, ProgressTitle.Push, (_, _) =>
        {
            started = true;
            return Task.FromResult<string?>(null);
        });

        Assert.Equal("Another operation is already running.", error);
        Assert.False(started);
        Assert.Equal("Pulling", _tab.Progress.Title);
        gate.SetResult(null);
        await first;
    });

    [Fact]
    public Task Run_WhileTheWindowCloses_DoesNotStart() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        var started = false;
        _runner.CloseAfterOperations = true;

        var error = await _runner.RunAsync(_tab, ProgressTitle.Push, (_, _) =>
        {
            started = true;
            return Task.FromResult<string?>(null);
        });
        await _runner.RunQuietAsync(_tab, "Stage all", _ =>
        {
            started = true;
            return Task.CompletedTask;
        });

        Assert.Equal("Woodpile is closing.", error);
        Assert.False(started);
        Assert.False(_tab.Progress.IsVisible);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Run_StoppedDuringAMerge_AsksToAbortIt(bool abort) => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        await StartConflictingMergeAsync();
        _dialogs.Answer(abort);

        await _runner.RunAsync(_tab, ProgressTitle.Pull, StopThenFinish);

        Assert.Equal(
            new ConfirmRequest(
                "Abort merge",
                "Abort the merge?",
                "All edits in the conflicted files and all staged changes are lost.",
                "Abort merge",
                Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.Equal(!abort, File.Exists(Path.Combine(_repo.RepoPath, ".git", "MERGE_HEAD")));
        if (abort)
        {
            Assert.Null(_tab.Progress.Error);
        }
    });

    [Fact]
    public Task Run_StoppedDuringAMerge_TakesTheDialogQueueOfTheTab() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        await StartConflictingMergeAsync();
        var read = new TaskCompletionSource();
        Task reading = null!;

        await _runner.RunAsync(_tab, ProgressTitle.Pull, (output, token) =>
        {
            // Another command starts to read while git runs.
            reading = _tab.DialogCommands.RunAsync(() => read.Task);
            return StopThenFinish(output, token);
        });

        Assert.Empty(_dialogs.Shown);
        read.SetResult();
        await reading;
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Abort_OfATabThatClosesDuringTheQuestion_RunsNothing(bool gone) => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        await StartConflictingMergeAsync();
        _dialogs.Answer(true, () =>
        {
            if (gone)
            {
                _main.Tabs.Remove(_tab);
            }
            else
            {
                _tab.Progress.IsClosing = true;
            }
        });

        await _runner.ConfirmAndAbortAsync(_tab);

        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, ".git", "MERGE_HEAD")));
    });

    [Fact]
    public Task Run_StoppedWhileTheTabCloses_AsksNothing() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        await StartConflictingMergeAsync();

        await _runner.RunAsync(_tab, ProgressTitle.Pull, (output, token) =>
        {
            _tab.Progress.IsClosing = true;
            return StopThenFinish(output, token);
        });

        Assert.Empty(_dialogs.Shown);
    });

    [Fact]
    public Task Run_StoppedWhileTheWindowCloses_AsksNothing() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        await StartConflictingMergeAsync();

        await _runner.RunAsync(_tab, ProgressTitle.Pull, (output, token) =>
        {
            _runner.CloseAfterOperations = true;
            return StopThenFinish(output, token);
        });

        Assert.Empty(_dialogs.Shown);
    });

    [Fact]
    public Task Run_StoppedNetworkOperation_AsksNothing() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        await StartConflictingMergeAsync();

        await _runner.RunAsync(_tab, ProgressTitle.Fetch, StopThenFinish, kind: ProgressKind.Network);

        Assert.Empty(_dialogs.Shown);
    });

    [Fact]
    public Task Run_StoppedRewrite_PointsToTheBackup() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        await _runner.RunAsync(_tab, ProgressTitle.For("Drop commit"), StopThenFinish, kind: ProgressKind.Rewrite);

        Assert.Equal("Git finished. To undo, restore the backup in Actions > Backups….", _main.StatusMessage);
        Assert.Empty(_dialogs.Shown);
    });

    [Fact]
    public Task Run_RewriteStoppedBeforeTheStart_HasNoBackupToPointTo() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        await _runner.RunAsync(_tab, ProgressTitle.For("Drop commit"), StopBeforeStart, kind: ProgressKind.Rewrite);

        Assert.Equal(string.Empty, _main.StatusMessage);
    });

    [Fact]
    public Task Run_StoppedAfterTheStep_SaysSo() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        await _runner.RunAsync(_tab, ProgressTitle.Pull, StopThenFinish);

        Assert.True(_tab.Progress.IsVisible);
        Assert.Equal(ProgressStopText.StoppedAfterStep, _tab.Progress.Detail);
        Assert.Contains("Stop requested. Git finished the current command.\n", _tab.Progress.Log);
    });

    [Theory]
    [InlineData(ProgressKind.Local, ProgressStopText.StoppedMessage)]
    [InlineData(ProgressKind.Network, "Operation cancelled.")]
    public Task Run_StoppedBeforeTheStart_SaysWhy(ProgressKind kind, string expected) => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        var error = await _runner.RunAsync(_tab, ProgressTitle.Pull, StopBeforeStart, kind: kind);

        Assert.Equal(expected, error);
    });

    [Fact]
    public Task RunQuiet_ShowsTheStatusUntilItEnds() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        _main.ActiveTab = _tab;
        var during = string.Empty;

        await _runner.RunQuietAsync(_tab, "Stage all", _ =>
        {
            during = _main.StatusMessage;
            return Task.CompletedTask;
        });

        Assert.Equal("Stage all…", during);
        Assert.Equal(string.Empty, _main.StatusMessage);
        Assert.Equal(0, _runner.QuietFailures);
    });

    [Fact]
    public Task RunQuiet_OfAnotherTab_LeavesTheStatus() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        _main.StatusMessage = "Refreshed";
        var during = string.Empty;

        await _runner.RunQuietAsync(_tab, "Stage all", _ =>
        {
            during = _main.StatusMessage;
            return Task.CompletedTask;
        });

        Assert.Equal("Refreshed", during);
        Assert.Equal("Refreshed", _main.StatusMessage);
    });

    [Fact]
    public Task RunQuiet_EndOfAnOlderCommand_KeepsTheStatusOfTheNewerOne() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        _main.ActiveTab = _tab;
        var older = new TaskCompletionSource();
        var newer = new TaskCompletionSource();
        var first = _runner.RunQuietAsync(_tab, "Stage", _ => older.Task);
        var second = _runner.RunQuietAsync(_tab, "Stage", _ => newer.Task);

        older.SetResult();
        await first;

        Assert.Equal("Stage…", _main.StatusMessage);
        newer.SetResult();
        await second;
        Assert.Equal(string.Empty, _main.StatusMessage);
    });

    [Fact]
    public Task RunQuiet_CountsEachFailureAndShowsIt() => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        var thrown = new InvalidOperationException("broken");
        _dialogs.Answer(FakeDialogs.Close);
        _dialogs.Answer(FakeDialogs.Close);

        await _runner.RunQuietAsync(_tab, "Stage all", _ => throw GitError("index.lock exists"));
        await _runner.RunQuietAsync(_tab, "Discard", _ => throw thrown);

        Assert.Equal(2, _runner.QuietFailures);
        Assert.Equal(
            [new ShownError("Stage all failed", "index.lock exists"), new ShownError("Discard failed", "broken")],
            _dialogs.Shown);
        Assert.Equal([("Discard", (Exception)thrown)], _logged);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RunningCommand_ReleasesTheGateOfItsTab(bool quiet) => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        var git = new TaskCompletionSource();
        var first = _tab.DialogCommands.RunAsync(() => quiet
            ? _runner.RunQuietAsync(_tab, "Discard", _ => git.Task)
            : _runner.RunAsync(_tab, ProgressTitle.Push, async (_, _) =>
            {
                await git.Task;
                return null;
            }));
        var opened = false;

        await _tab.DialogCommands.RunAsync(() =>
        {
            opened = true;
            return Task.CompletedTask;
        });

        Assert.True(opened);
        git.SetResult();
        await first;
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CommandWithoutTheGate_KeepsTheGateOfTheCommandThatReads(bool quiet) => UiThread.Run(async () =>
    {
        await OpenTabAsync();

        var read = new TaskCompletionSource();
        var reading = _tab.DialogCommands.RunAsync(() => read.Task);
        if (quiet)
        {
            await _runner.RunQuietAsync(_tab, "Stage all", _ => Task.CompletedTask);
        }
        else
        {
            await _runner.RunAsync(_tab, ProgressTitle.Commit, Succeed);
        }

        var opened = 0;
        Task OpenAsync()
        {
            opened++;
            return Task.CompletedTask;
        }

        await _tab.DialogCommands.RunAsync(OpenAsync);
        Assert.Equal(0, opened);

        read.SetResult();
        await reading;
        await _tab.DialogCommands.RunAsync(OpenAsync);
        Assert.Equal(1, opened);
    });

    private static Task<string?> Succeed(Action<string> output, CancellationToken token) => Task.FromResult<string?>(null);

    private Task<string?> StopThenFinish(Action<string> output, CancellationToken token)
    {
        _tab.Progress.RequestStop();
        return Succeed(output, token);
    }

    private Task<string?> StopBeforeStart(Action<string> output, CancellationToken token)
    {
        _tab.Progress.RequestStop();
        token.ThrowIfCancellationRequested();
        return Succeed(output, token);
    }

    private static GitException GitError(string standardError) => new("git", ["push"], "repo", 1, standardError);

    private async Task StartConflictingMergeAsync()
    {
        _repo.Branch("other");
        _repo.WriteFile("a.txt", "ours");
        _repo.Commit("Ours");
        _repo.Checkout("other");
        _repo.WriteFile("a.txt", "theirs");
        _repo.Commit("Theirs");
        _repo.Checkout("main");
        await Assert.ThrowsAsync<GitException>(() => _repo.Runner.RunAsync(_repo.RepoPath, ["merge", "other"]));
        await _tab.RefreshStatusAsync();
        Assert.True(_tab.CanAbortOperation);
    }
}
