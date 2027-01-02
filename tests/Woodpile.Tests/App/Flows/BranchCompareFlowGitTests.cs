using System.Globalization;
using System.Text;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class BranchCompareFlowGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-compare-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;
    private readonly string _mainSha = string.Empty;
    private readonly string _featureSha = string.Empty;
    private readonly string _featureSharedSha = string.Empty;

    public BranchCompareFlowGitTests()
    {
        (_mainSha, _featureSha, _featureSharedSha) = SharedStart.CopyTo(_repo, nameof(BranchCompareFlowGitTests), repo =>
        {
            static string Head(TempRepo repo) => repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

            repo.WriteFile("base.txt", "base\n");
            repo.Commit("Base");
            repo.Run("switch", "--quiet", "-c", "feature");
            repo.WriteFile("feature.txt", "feature one\n");
            repo.Commit("Feature one");
            var featureSharedSha = Head(repo);
            repo.WriteFile("second.txt", "feature two\n");
            repo.Commit("Feature two");
            var featureSha = Head(repo);
            repo.Run("switch", "--quiet", "main");
            repo.WriteFile("main.txt", "main\n");
            repo.Commit("Main one");
            var mainSha = Head(repo);
            return (mainSha, featureSha, featureSharedSha);
        });
    }

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public Task PinnedShas_KeepTheComparisonWhenBranchesMoveWhileTheDialogIsOpen() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var selectedBefore = _tab.CommitDetails.SelectedCommit?.Sha;
        _dialogs.AnswerAsync(null, async () =>
        {
            var request = Assert.IsType<BranchCompareDialogRequest>(_dialogs.Shown.Last());
            Assert.Equal(("main", _mainSha, "feature", _featureSha), PinnedOf(request.ViewModel));

            _repo.WriteFile("main-two.txt", "main two\n");
            _repo.Commit("Main two");
            _repo.Run("switch", "--quiet", "feature");
            _repo.WriteFile("feature-three.txt", "feature three\n");
            _repo.Commit("Feature three");
            _repo.Run("switch", "--quiet", "main");

            await request.ViewModel.LoadAsync();
            await _ui.WaitForObservedAsync();
        });

        await _main.BranchCompare.CompareLocalBranchAsync(_tab, "feature");

        var viewModel = Assert.IsType<BranchCompareDialogRequest>(Assert.Single(_dialogs.Shown)).ViewModel;
        Assert.Equal(("main", _mainSha, "feature", _featureSha), PinnedOf(viewModel));
        Assert.Equal(["Main one"], viewModel.CurrentCommits.Select(commit => commit.Subject));
        Assert.Equal(["Feature two", "Feature one"], viewModel.SelectedCommits.Select(commit => commit.Subject));
        Assert.Equal(["feature.txt", "second.txt"], viewModel.ChangedFiles.Select(file => file.Path).OrderBy(path => path));
        Assert.Equal("feature.txt", viewModel.DiffHeader);
        Assert.NotNull(viewModel.DiffLines);
        Assert.Contains(viewModel.DiffLines!, line => line.Text == "feature one");
        Assert.Equal(selectedBefore, _tab.CommitDetails.SelectedCommit?.Sha);
        viewModel.Dispose();
    });

    [Fact]
    public Task MissingBranchWithConflictingTag_ShowsTheGenericErrorAndOpensNoComparison() => UiThread.Run(async () =>
    {
        _repo.Run("tag", "refs/heads/no-such-branch");
        await OpenAsync();
        _dialogs.Answer(FakeDialogs.Close);
        var before = GitState();

        await _main.BranchCompare.CompareLocalBranchAsync(_tab, "no-such-branch");

        var error = Assert.IsType<ShownError>(Assert.Single(_dialogs.Shown));
        Assert.Equal("Compare branches", error.Title);
        Assert.Contains("Could not open the branch comparison. Try again.", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("fatal", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("no-such-branch", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, GitState());
    });

    [Fact]
    public Task ChosenCommit_OpensInHistory() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _dialogs.Answer(_featureSharedSha);

        await _main.BranchCompare.CompareLocalBranchAsync(_tab, "feature");

        Assert.IsType<BranchCompareDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(_featureSharedSha, _tab.CommitDetails.SelectedCommit?.Sha);
        Assert.Equal("Feature one", _tab.CommitDetails.SelectedCommit?.Subject);
        Assert.True(_tab.ShowAllBranches);
    });

    [Fact]
    public Task PreviewingACommit_ShowsItsChangesWithoutChangingHistoryOrGit() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await _tab.LoadHistoryAsync();
        var selectedBefore = _tab.CommitDetails.SelectedCommit?.Sha;
        var before = GitState();
        _dialogs.AnswerAsync(null, async () =>
        {
            var request = Assert.IsType<BranchCompareDialogRequest>(_dialogs.Shown.Last());
            var viewModel = request.ViewModel;
            await viewModel.LoadAsync();
            await _ui.WaitForObservedAsync();
            var commit = viewModel.SelectedCommits.Single(item => item.Subject == "Feature two");

            viewModel.PreviewCommit(commit);
            await _ui.WaitForObservedAsync();

            Assert.True(viewModel.IsPreviewingCommit);
            Assert.Equal("Changes in " + commit.ShortSha, viewModel.FilesTitle);
            Assert.Equal("second.txt", Assert.Single(viewModel.ChangedFiles).Path);
            Assert.Equal("second.txt", viewModel.DiffHeader);
            Assert.NotNull(viewModel.DiffLines);
            Assert.Contains(viewModel.DiffLines!, line => line.Kind == DiffLineKind.Added && line.Text == "feature two");
            Assert.Equal(selectedBefore, _tab.CommitDetails.SelectedCommit?.Sha);
            Assert.Equal(before, GitState());
        });

        await _main.BranchCompare.CompareLocalBranchAsync(_tab, "feature");

        var viewModel = Assert.IsType<BranchCompareDialogRequest>(Assert.Single(_dialogs.Shown)).ViewModel;
        Assert.Equal(selectedBefore, _tab.CommitDetails.SelectedCommit?.Sha);
        Assert.Equal(before, GitState());
        viewModel.Dispose();
    });

    [Fact]
    public Task CancelAndLoadedComparison_ChangeNothingInGitOrTheSelection() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await _tab.LoadHistoryAsync();
        await _tab.SelectCommitByShaAsync(_mainSha);
        var selectedBefore = _tab.CommitDetails.SelectedCommit?.Sha;
        var before = GitState();
        _dialogs.AnswerAsync(null, async () =>
        {
            var request = Assert.IsType<BranchCompareDialogRequest>(_dialogs.Shown.Last());
            await request.ViewModel.LoadAsync();
            await _ui.WaitForObservedAsync();
            Assert.NotNull(request.ViewModel.DiffLines);
        });

        await _main.BranchCompare.CompareLocalBranchAsync(_tab, "feature");

        var request = Assert.IsType<BranchCompareDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(before, GitState());
        Assert.Equal(selectedBefore, _tab.CommitDetails.SelectedCommit?.Sha);
        Assert.Equal(["Main one"], request.ViewModel.CurrentCommits.Select(commit => commit.Subject));
        Assert.Equal(["Feature two", "Feature one"], request.ViewModel.SelectedCommits.Select(commit => commit.Subject));
        request.ViewModel.Dispose();
    });

    [Fact]
    public Task RemoteBranch_ResolvesTheRemoteRefAndUsesItsLabel() => UiThread.Run(async () =>
    {
        var remote = Path.Combine(_repo.RepoPath, ".git", "remote.git");
        _repo.Run("init", "--bare", "--quiet", remote);
        _repo.Run("remote", "add", "origin", remote);
        _repo.Run("push", "--quiet", "origin", "feature");
        _repo.Run("fetch", "--quiet", "origin");
        await OpenAsync();
        _dialogs.AnswerAsync(null, async () =>
        {
            var request = Assert.IsType<BranchCompareDialogRequest>(_dialogs.Shown.Last());
            await request.ViewModel.LoadAsync();
            await _ui.WaitForObservedAsync();
            Assert.Equal("origin/feature", request.ViewModel.SelectedLabel);
            Assert.Equal(_featureSha, request.ViewModel.SelectedSha);
            Assert.Contains("origin/feature", request.ViewModel.PinnedText, StringComparison.Ordinal);
            Assert.Equal(["Feature two", "Feature one"], request.ViewModel.SelectedCommits.Select(commit => commit.Subject));
            Assert.Contains(request.ViewModel.ChangedFiles, file => file.Path == "feature.txt");
        });

        await _main.BranchCompare.CompareRemoteBranchAsync(_tab, "origin/feature");

        Assert.IsType<BranchCompareDialogRequest>(Assert.Single(_dialogs.Shown));
    });

    [Fact]
    public Task ExternallySwitchedBranch_PinsActualHeadInsteadOfStaleTabLabel() => UiThread.Run(async () =>
    {
        _repo.Run("switch", "--quiet", "-c", "other");
        _repo.WriteFile("other.txt", "other\n");
        _repo.Commit("Other one");
        var otherSha = Head();
        _repo.Run("switch", "--quiet", "main");
        await OpenAsync();
        Assert.Equal("main", _tab.BranchName);
        _repo.Run("switch", "--quiet", "other");
        _dialogs.Answer(null);

        await _main.BranchCompare.CompareLocalBranchAsync(_tab, "feature");

        var request = Assert.IsType<BranchCompareDialogRequest>(Assert.Single(_dialogs.Shown));
        var viewModel = request.ViewModel;
        await viewModel.LoadAsync();
        await _ui.WaitForObservedAsync();
        Assert.Equal("main", _tab.BranchName);
        Assert.Equal(("other", otherSha, "feature", _featureSha), PinnedOf(viewModel));
        Assert.Equal(["Other one", "Main one"], viewModel.CurrentCommits.Select(commit => commit.Subject));
        Assert.Equal(["Feature two", "Feature one"], viewModel.SelectedCommits.Select(commit => commit.Subject));
        Assert.Contains(viewModel.ChangedFiles, file => file.Path == "feature.txt");
        Assert.Contains(viewModel.DiffLines!, line => line.Text == "feature one");
        viewModel.Dispose();
    });

    [Fact]
    public Task DetachedHead_UsesHeadLabelAndPinsActualCommit() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _repo.Run("checkout", "--quiet", "--detach", _featureSha);
        _dialogs.Answer(null);

        await _main.BranchCompare.CompareLocalBranchAsync(_tab, "main");

        var viewModel = Assert.IsType<BranchCompareDialogRequest>(Assert.Single(_dialogs.Shown)).ViewModel;
        await viewModel.LoadAsync();
        await _ui.WaitForObservedAsync();
        Assert.Equal("HEAD", viewModel.CurrentLabel);
        Assert.Equal(_featureSha, viewModel.CurrentSha);
        Assert.Equal("main", viewModel.SelectedLabel);
        Assert.Equal(_mainSha, viewModel.SelectedSha);
        Assert.Equal("HEAD...main", viewModel.ComparisonTitle);
        Assert.Contains(viewModel.CurrentCommits, commit => commit.Subject == "Feature two");
        Assert.Contains(viewModel.SelectedCommits, commit => commit.Subject == "Main one");
        viewModel.Dispose();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task UnreachablePinnedCommit_IsRevealedInHistoryWithoutCreatingARef(bool showAllBranches) => UiThread.Run(async () =>
    {
        _repo.Run("branch", "-D", "feature");
        await OpenAsync();
        await _tab.SetHistoryScopeAsync(showAllBranches);
        _repo.Run("update-ref", "refs/remotes/origin/feature", _featureSha);
        Assert.DoesNotContain(_featureSha, string.Join("\n", _tab.HistoryItems!.Cast<HistoryRow>().Select(row => row.Sha)));
        _dialogs.AnswerAsync(_featureSha, async () =>
        {
            var request = Assert.IsType<BranchCompareDialogRequest>(_dialogs.Shown.Last());
            await request.ViewModel.LoadAsync();
            await _ui.WaitForObservedAsync();
            _repo.Run("update-ref", "-d", "refs/remotes/origin/feature");
        });

        await _main.BranchCompare.CompareRemoteBranchAsync(_tab, "origin/feature");

        var viewModel = Assert.IsType<BranchCompareDialogRequest>(Assert.Single(_dialogs.Shown)).ViewModel;
        Assert.Equal(_featureSha, _tab.CommitDetails.SelectedCommit?.Sha);
        Assert.Equal("Feature two", _tab.CommitDetails.SelectedCommit?.Subject);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
        Assert.DoesNotContain(
            _featureSha,
            _repo.Run("for-each-ref", "--format=%(refname) %(objectname)").StandardOutput);
        viewModel.Dispose();
    });

    [Fact]
    public Task PinnedReveal_MissingCommitClearsThePinAndLoadsNormalHistory() => UiThread.Run(async () =>
    {
        var log = new MemoryCommandLog();
        await OpenAsync(new GitRunner(_repo.Runner.ExecutablePath, log));
        var vanishedSha = new string('f', 40);
        var beforeReveal = log.Entries.Count;

        await _tab.SelectCommitByShaAsync(vanishedSha, includePinnedRevision: true);

        var revealCommands = log.Entries.Skip(beforeReveal).ToArray();
        Assert.Contains(revealCommands, entry => entry.Arguments.Contains("--batch-check"));
        Assert.Contains(revealCommands, entry => entry.Arguments.Contains("log"));
        Assert.DoesNotContain(revealCommands, entry => entry.Arguments.Contains(vanishedSha));
        Assert.Equal("4 commits", _tab.HistorySummary);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _mainSha);

        var beforeReload = log.Entries.Count;
        await _tab.LoadHistoryAsync();

        var reloadCommands = log.Entries.Skip(beforeReload).ToArray();
        Assert.Contains(reloadCommands, entry => entry.Arguments.Contains("log"));
        Assert.DoesNotContain(reloadCommands, entry => entry.Arguments.Contains("--batch-check"));
        Assert.DoesNotContain(reloadCommands, entry => entry.Arguments.Contains(vanishedSha));
        Assert.Equal("4 commits", _tab.HistorySummary);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _mainSha);
    });

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task PinnedReveal_AfterTheExistenceCheck_RecoversOnlyForAMissingPin(bool logFails, bool pinDisappears) => UiThread.Run(async () =>
    {
        _repo.Run("branch", "-D", "feature");
        var probeCount = 0;
        var armed = false;
        string ObjectPath(string sha) => Path.Combine(_repo.RepoPath, ".git", "objects", sha[..2], sha[2..]);
        var log = new ObservingCommandLog(entry =>
        {
            if (!armed)
            {
                return;
            }

            if (entry.Arguments.Contains("--batch-check") && Interlocked.Increment(ref probeCount) == 1)
            {
                // A missing parent makes git log fail even with --ignore-missing.
                var prune = logFails ? _featureSharedSha : _featureSha;
                File.Move(ObjectPath(prune), Path.Combine(_folder, "pruned-first"));
            }
            else if (pinDisappears && entry.Arguments.Contains("log") && entry.Arguments.Contains(_featureSha)
                && entry.ExitCode is not (null or 0))
            {
                File.Move(ObjectPath(_featureSha), Path.Combine(_folder, "pruned-pin"));
            }
        });
        await OpenAsync(new GitRunner(_repo.Runner.ExecutablePath, log));
        var beforeReveal = log.Commands.Entries.Count;
        armed = true;

        await _tab.SelectCommitByShaAsync(_featureSha, includePinnedRevision: true);

        Assert.Equal(2, probeCount);
        var commands = log.Commands.Entries.Skip(beforeReveal)
            .Where(entry => entry.Arguments.Contains("log") && entry.Arguments.Contains("--date-order"))
            .ToArray();
        var pinnedLog = Assert.Single(commands, entry => entry.Arguments.Contains(_featureSha));
        Assert.Equal(logFails, pinnedLog.ExitCode is not (null or 0));
        if (!pinDisappears)
        {
            Assert.Single(commands);
            Assert.StartsWith("Could not load the history.", _tab.HistorySummary, StringComparison.Ordinal);
            return;
        }

        Assert.Equal(logFails ? 2 : 1, commands.Length);
        Assert.Equal(0, commands[^1].ExitCode);
        if (logFails)
        {
            Assert.DoesNotContain(_featureSha, commands[1].Arguments);
        }
        Assert.Equal("2 commits", _tab.HistorySummary);

        await _tab.LoadHistoryAsync();

        Assert.Equal(2, probeCount);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _mainSha);
    });

    [Fact]
    public Task PendingPinnedReveal_SurvivesReplacementReloadWhenOldRowsStillShowTheCommit() => UiThread.Run(async () =>
    {
        _repo.Run("branch", "-D", "feature");
        _repo.Run("update-ref", "refs/remotes/origin/feature", _featureSha);
        await OpenAsync();
        await _tab.SetHistoryScopeAsync(true);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
        _dialogs.AnswerAsync(_featureSha, async () =>
        {
            var request = Assert.IsType<BranchCompareDialogRequest>(_dialogs.Shown.Last());
            await request.ViewModel.LoadAsync();
            await _ui.WaitForObservedAsync();
            _repo.Run("update-ref", "-d", "refs/remotes/origin/feature");
        });

        await _main.BranchCompare.CompareRemoteBranchAsync(_tab, "origin/feature");

        var viewModel = Assert.IsType<BranchCompareDialogRequest>(Assert.Single(_dialogs.Shown)).ViewModel;
        Assert.Equal(_featureSha, _tab.CommitDetails.SelectedCommit?.Sha);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);

        var oldItems = _tab.HistoryItems;
        var firstBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _tab.HistoryBatchGateForTests = async (batch, token) =>
        {
            if (batch == 1)
            {
                firstBatch.TrySetResult();
                await releaseBatch.Task.WaitAsync(token);
            }
        };
        var reload = _tab.LoadHistoryAsync();
        await firstBatch.Task.WaitAsync(TimeSpan.FromSeconds(10));
        releaseBatch.TrySetResult();
        await reload;
        _tab.HistoryBatchGateForTests = null;

        Assert.NotSame(oldItems, _tab.HistoryItems);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
        Assert.Equal(_featureSha, _tab.CommitDetails.SelectedCommit?.Sha);
        Assert.DoesNotContain(
            _featureSha,
            _repo.Run("for-each-ref", "--format=%(refname) %(objectname)").StandardOutput);
        viewModel.Dispose();
    });

    [Fact]
    public Task PendingPinnedReveal_SurvivesARefreshThatCancelsTheForcedLoad() => UiThread.Run(async () =>
    {
        _repo.Run("branch", "-D", "feature");
        await OpenAsync();
        await _tab.SetHistoryScopeAsync(true);
        Assert.DoesNotContain(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);

        var firstBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _tab.HistoryBatchGateForTests = async (batch, token) =>
        {
            if (batch == 1)
            {
                firstBatch.TrySetResult();
                await releaseFirst.Task.WaitAsync(token);
            }
        };
        var jump = _tab.SelectCommitByShaAsync(_featureSha, includePinnedRevision: true);
        await firstBatch.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _tab.HistoryBatchGateForTests = null;
        var refresh = _tab.LoadHistoryAsync();
        releaseFirst.TrySetResult();
        await refresh;
        await jump;

        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
        Assert.Equal(_featureSha, _tab.CommitDetails.SelectedCommit?.Sha);
        Assert.DoesNotContain(
            _featureSha,
            _repo.Run("for-each-ref", "--format=%(refname) %(objectname)").StandardOutput);
    });

    [Fact]
    public Task PinnedReveal_FoundInOldRows_RestartsAnOrdinaryRefresh() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await _tab.SetHistoryScopeAsync(true);
        await _tab.SelectCommitByShaAsync(_featureSha);
        var oldItems = _tab.HistoryItems;
        Assert.Equal(_featureSha, _tab.CommitDetails.SelectedCommit?.Sha);
        _repo.Run("branch", "-D", "feature");

        var beforePublication = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _tab.HistoryBatchGateForTests = async (_, token) =>
        {
            beforePublication.TrySetResult(token);
            await releaseBatch.Task.WaitAsync(token);
        };
        var refresh = _tab.LoadHistoryAsync();
        var refreshToken = await beforePublication.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Same(oldItems, _tab.HistoryItems);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);

        _tab.HistoryBatchGateForTests = null;
        var jump = _tab.SelectCommitByShaAsync(_featureSha, includePinnedRevision: true);
        releaseBatch.TrySetResult();
        await Task.WhenAll(refresh, jump);

        Assert.NotSame(oldItems, _tab.HistoryItems);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
        Assert.Equal(_featureSha, _tab.CommitDetails.SelectedCommit?.Sha);
        Assert.True(refreshToken.IsCancellationRequested);

        await _tab.LoadHistoryAsync();

        Assert.DoesNotContain(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
    });

    [Fact]
    public Task PinnedReveal_RepeatedDuringItsLoad_DoesNotRestartIt() => UiThread.Run(async () =>
    {
        _repo.Run("branch", "-D", "feature");
        await OpenAsync();
        Assert.DoesNotContain(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);

        var beforePublication = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _tab.HistoryBatchGateForTests = async (_, token) =>
        {
            beforePublication.TrySetResult(token);
            await releaseBatch.Task.WaitAsync(token);
        };
        var firstJump = _tab.SelectCommitByShaAsync(_featureSha, includePinnedRevision: true);
        var historyToken = await beforePublication.Task.WaitAsync(TimeSpan.FromSeconds(10));

        _tab.HistoryBatchGateForTests = null;
        var secondJump = _tab.SelectCommitByShaAsync(_featureSha, includePinnedRevision: true);
        releaseBatch.TrySetResult();
        await Task.WhenAll(firstJump, secondJump);

        Assert.False(historyToken.IsCancellationRequested);
        Assert.Equal(_featureSha, _tab.CommitDetails.SelectedCommit?.Sha);

        await _tab.LoadHistoryAsync();

        Assert.DoesNotContain(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
    });

    [Fact]
    public Task PendingPinnedReveal_SurvivesReloadAfterTheFirstBatchSelectedIt() => UiThread.Run(async () =>
    {
        var import = new StringBuilder();
        for (var index = 0; index < 520; index++)
        {
            const string author = "Woodpile Test <dev@example.com> 1700000000 +0000";
            var subject = $"Older change {index}";
            import.Append("commit refs/heads/older-history\n")
                .Append(CultureInfo.InvariantCulture, $"committer {author}\ndata {subject.Length}\n{subject}\n");
        }

        await _repo.Runner.RunAsync(_repo.RepoPath, ["fast-import", "--quiet"],
            new GitOptions { StandardInput = import.ToString() });
        await OpenAsync();
        Assert.DoesNotContain(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);

        var firstBatch = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _tab.HistoryBatchGateForTests = async (batch, token) =>
        {
            if (batch == 1)
            {
                firstBatch.TrySetResult(token);
                await releaseBatch.Task.WaitAsync(token);
            }
        };
        var jump = _tab.SelectCommitByShaAsync(_featureSha, includePinnedRevision: true);
        var originalToken = await firstBatch.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var partialHistory = _tab.HistoryItems!;
        Assert.Equal(500, partialHistory.Count);
        Assert.Equal(_featureSha, _tab.CommitDetails.SelectedCommit?.Sha);
        Assert.False(jump.IsCompleted);

        _repo.Run("branch", "-D", "feature");
        _tab.HistoryBatchGateForTests = null;
        var reload = _tab.LoadHistoryAsync();
        Assert.True(originalToken.IsCancellationRequested);
        releaseBatch.TrySetResult();
        await Task.WhenAll(jump, reload);

        Assert.NotSame(partialHistory, _tab.HistoryItems);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
        Assert.Equal(_featureSha, _tab.CommitDetails.SelectedCommit?.Sha);

        await _tab.LoadHistoryAsync();

        Assert.DoesNotContain(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
    });

    [Fact]
    public Task PinnedReveal_ThroughExcludingFilter_IsClearedForALaterSelection() => UiThread.Run(async () =>
    {
        _repo.Run("branch", "-D", "feature");
        _repo.Run(
            "-c", "user.name=Other",
            "-c", "user.email=other@example.invalid",
            "commit", "--allow-empty", "--quiet", "-m", "Other main");
        var otherSha = Head();
        await OpenAsync();
        await _tab.SetHistoryScopeAsync(true);
        Assert.DoesNotContain(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
        var otherAuthor = _tab.FilterAuthorItems.Single(item => item.Name == "Other");
        otherAuthor.IsSelected = true;
        await _ui.WaitForObservedAsync();
        Assert.True(_tab.HasActiveFilter);
        Assert.DoesNotContain(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);

        await _tab.SelectCommitByShaAsync(_featureSha, includePinnedRevision: true);

        Assert.False(_tab.HasActiveFilter);
        Assert.Equal(_featureSha, _tab.CommitDetails.SelectedCommit?.Sha);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
        var otherRow = _tab.HistoryItems!.Cast<HistoryRow>().Single(row => row.Sha == otherSha);
        _tab.CommitDetails.SelectedCommit = otherRow;
        Assert.Equal(otherSha, _tab.CommitDetails.SelectedCommit?.Sha);

        await _tab.LoadHistoryAsync();

        Assert.Equal(otherSha, _tab.CommitDetails.SelectedCommit?.Sha);
    });

    [Fact]
    public Task PinnedReveal_ThroughMatchingFilter_IsClearedForALaterSelection() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await _tab.SetHistoryScopeAsync(true);
        var author = _tab.FilterAuthorItems.Single(item => item.Name == "Woodpile Test");
        author.IsSelected = true;
        await _ui.WaitForObservedAsync();
        Assert.True(_tab.HasActiveFilter);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
        var itemsBefore = _tab.HistoryItems;

        await _tab.SelectCommitByShaAsync(_featureSha, includePinnedRevision: true);

        Assert.Same(itemsBefore, _tab.HistoryItems);
        Assert.Equal(_featureSha, _tab.CommitDetails.SelectedCommit?.Sha);
        await _tab.LoadHistoryAsync();

        Assert.True(_tab.HasActiveFilter);
        Assert.Equal(_featureSha, _tab.CommitDetails.SelectedCommit?.Sha);
        Assert.Contains(_tab.HistoryItems!.Cast<HistoryRow>(), row => row.Sha == _featureSha);
        var otherRow = _tab.HistoryItems!.Cast<HistoryRow>().Single(row => row.Sha == _mainSha);
        _tab.CommitDetails.SelectedCommit = otherRow;
        Assert.Equal(_mainSha, _tab.CommitDetails.SelectedCommit?.Sha);

        await _tab.LoadHistoryAsync();

        Assert.Equal(_mainSha, _tab.CommitDetails.SelectedCommit?.Sha);
    });

    [Fact]
    public Task UnbornCurrentBranch_ShowsErrorWithoutResolvingHeadAgain() => UiThread.Run(async () =>
    {
        _repo.Run("checkout", "--quiet", "--orphan", "empty");
        _repo.Run("rm", "-rf", "--cached", ".");
        var log = new MemoryCommandLog();
        await OpenAsync(new GitRunner(_repo.Runner.ExecutablePath, log));
        _dialogs.Answer(FakeDialogs.Close);
        var before = log.Entries.Count;

        await _main.BranchCompare.CompareLocalBranchAsync(_tab, "main");

        var error = Assert.IsType<ShownError>(Assert.Single(_dialogs.Shown));
        Assert.Equal("Compare branches", error.Title);
        Assert.Contains("Could not open the branch comparison. Try again.", error.Message, StringComparison.Ordinal);
        var commands = log.Entries.Skip(before).ToList();
        Assert.DoesNotContain(
            commands,
            entry => entry.Arguments.Contains("rev-parse") && entry.Arguments.Contains("HEAD"));
    });

    [Fact]
    public Task ManualSelection_ClearsPendingPinnedRevealDuringALoad() => UiThread.Run(async () =>
    {
        _repo.Run("branch", "-D", "feature");
        await OpenAsync();
        await _tab.SetHistoryScopeAsync(true);
        var baseSha = _repo.Run("rev-parse", "HEAD~1").StandardOutput.Trim();
        var baseRow = _tab.HistoryItems!.Cast<HistoryRow>().Single(row => row.Sha == baseSha);
        var firstBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _tab.HistoryBatchGateForTests = async (batch, token) =>
        {
            if (batch == 1)
            {
                firstBatch.TrySetResult();
                await releaseBatch.Task.WaitAsync(token);
            }
        };
        var jump = _tab.SelectCommitByShaAsync(_featureSha, includePinnedRevision: true);
        await firstBatch.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var manual = _tab.CommitDetails.ShowSingleCommitAsync(baseRow);
        Assert.Equal(baseSha, _tab.CommitDetails.SelectedCommit?.Sha);
        releaseBatch.TrySetResult();
        await jump;
        await manual;
        _tab.HistoryBatchGateForTests = null;
        await _ui.WaitForObservedAsync();

        Assert.Equal(baseSha, _tab.CommitDetails.SelectedCommit?.Sha);
        await _tab.LoadHistoryAsync();
        Assert.Equal(baseSha, _tab.CommitDetails.SelectedCommit?.Sha);
    });

    [Fact]
    public Task UnrelatedHistory_ShowsCommitsOnBothSidesAndTheNoCommonHistoryMessage() => UiThread.Run(async () =>
    {
        _repo.Run("checkout", "--quiet", "--orphan", "orphan");
        _repo.Run("rm", "-rf", "--cached", ".");
        File.Delete(Path.Combine(_repo.RepoPath, "base.txt"));
        File.Delete(Path.Combine(_repo.RepoPath, "main.txt"));
        _repo.WriteFile("orphan.txt", "orphan\n");
        _repo.Commit("Orphan root");
        _repo.Run("switch", "--quiet", "main");
        await OpenAsync();
        _dialogs.AnswerAsync(null, async () =>
        {
            var request = Assert.IsType<BranchCompareDialogRequest>(_dialogs.Shown.Last());
            await request.ViewModel.LoadAsync();
            await _ui.WaitForObservedAsync();
            Assert.True(request.ViewModel.IsUnrelatedHistory);
            Assert.False(request.ViewModel.HasFiles);
            Assert.Contains("no common history", request.ViewModel.FilesEmptyText, StringComparison.Ordinal);
            Assert.Contains("no common history", request.ViewModel.DiffPlaceholderText, StringComparison.Ordinal);
        });

        await _main.BranchCompare.CompareLocalBranchAsync(_tab, "orphan");

        var viewModel = Assert.IsType<BranchCompareDialogRequest>(Assert.Single(_dialogs.Shown)).ViewModel;
        Assert.Contains(viewModel.CurrentCommits, commit => commit.Subject == "Main one");
        Assert.Contains(viewModel.SelectedCommits, commit => commit.Subject == "Orphan root");
        viewModel.Dispose();
    });

    private static (string CurrentLabel, string CurrentSha, string SelectedLabel, string SelectedSha) PinnedOf(
        BranchCompareViewModel viewModel) =>
        (viewModel.CurrentLabel, viewModel.CurrentSha, viewModel.SelectedLabel, viewModel.SelectedSha);

    private string Head() => _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

    private async Task OpenAsync(GitRunner? runner = null)
    {
        _main = TestMainViewModel.Create(new SettingsStore(Path.Combine(_folder, "settings.json")), _ui, _dialogs);
        _tab = await TestTab.OpenAsync(_repo, _ui, runner: runner);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        await _tab.RefreshInfoAsync();
        await _tab.LoadHistoryAsync();
        _tab.SetRefreshMode(RefreshMode.Paused);
    }

    private string GitState() => string.Join(
        "\n---\n",
        _repo.Run("rev-parse", "HEAD").StandardOutput,
        _repo.Run("status", "--porcelain").StandardOutput,
        _repo.Run("for-each-ref", "--format=%(refname) %(objectname)").StandardOutput,
        _repo.Run("diff").StandardOutput,
        _repo.Run("diff", "--cached").StandardOutput);

    private sealed class ObservingCommandLog(Action<CommandLogEntry> onLog) : ICommandLog
    {
        public MemoryCommandLog Commands { get; } = new();

        public void Log(CommandLogEntry entry)
        {
            Commands.Log(entry);
            onLog(entry);
        }
    }
}
