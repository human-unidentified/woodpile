using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.ViewModels.Flows;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RewriteFlowGitTests : IDisposable
{
    private static readonly ConfirmOption StashBeforeResetOption = new(
        "Stash local changes first",
        "Puts your uncommitted changes and untracked files into a stash before the reset (git stash push --include-untracked).",
        "Uncommitted changes will be lost.");

    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-rewrite-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private SettingsStore _store = null!;
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;
    private RewriteFlow _flow = null!;

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public async Task RewordHead_UsesAmendAndCreatesBackup()
    {
        StartOneCommit();
        await OpenAsync();
        var original = Head();
        var commit = await SelectCommitAsync("HEAD");
        var settings = ReadSettings();
        _dialogs.Answer("First amended");
        _dialogs.Answer(new ConfirmOptionResult(false, true));

        await _flow.RewordAsync(_tab, commit);

        Assert.Equal(["First amended"], Subjects());
        Assert.NotEqual(original, Head());
        Assert.Equal(settings, ReadSettings());
        var messageRequest = Assert.IsType<CommitMessageDialogRequest>(_dialogs.Shown[0]);
        Assert.Equal("Reword commit", messageRequest.Title);
        Assert.Equal("First", messageRequest.InitialMessage.Trim());
        Assert.Equal((_main.CommitGuideColumn, _main.ShowCommitGuide), (messageRequest.GuideColumn, messageRequest.ShowGuide));
        Assert.Equal(_main.Diff.Font, messageRequest.Font);
        Assert.Null(messageRequest.BlockedReason("First amended"));
        var backup = Assert.Single(await BackupsAsync());
        Assert.Equal((BackupKind.Head, original), (backup.Kind, backup.Sha));
        var undoRequest = Assert.IsType<ConfirmOptionRequest>(_dialogs.Shown[1]);
        Assert.Equal("Reword commit", undoRequest.Title);
        Assert.Equal($"Reword commit completed. Undo the rewrite and return to {backup.ShortSha}?", undoRequest.Question);
        Assert.Equal(("Undo", "Keep", false, true), (undoRequest.ConfirmText, undoRequest.CancelText, undoRequest.Dangerous, undoRequest.CancelIsDefault));
        Assert.Null(undoRequest.Option);
        Assert.Null(undoRequest.BlockedReason);
        Assert.NotNull(undoRequest.ReadBlockedReason);
        Assert.Null(await undoRequest.ReadBlockedReason!(true));
        Assert.Equal($"Reword commit completed. Backup: {backup.RefName}", _main.StatusMessage);
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task Reword_Cancelled_ChangesNothingAndSavesNothing()
    {
        CreateThreeCommits();
        await OpenAsync();
        var original = Head();
        var commit = await SelectCommitAsync("HEAD~1");
        var settings = ReadSettings();
        _dialogs.Answer(null);

        await _flow.RewordAsync(_tab, commit);

        var request = Assert.IsType<CommitMessageDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal("Second", request.InitialMessage.Trim());
        Assert.Equal(original, Head());
        Assert.Equal(["First", "Second", "Third"], Subjects());
        Assert.Empty(await BackupsAsync());
        Assert.False(_tab.Progress.IsVisible);
        Assert.Equal(settings, ReadSettings());
    }

    [Fact]
    public async Task Reword_BlankMessage_ShowsErrorAndChangesNothing()
    {
        StartOneCommit();
        await OpenAsync();
        var original = Head();
        var commit = await SelectCommitAsync("HEAD");
        _dialogs.Answer("   ");
        _dialogs.Answer(FakeDialogs.Close);

        await _flow.RewordAsync(_tab, commit);

        Assert.IsType<CommitMessageDialogRequest>(_dialogs.Shown[0]);
        Assert.Equal(
            new ShownError("Reword commit", "Commit message is required."),
            Assert.IsType<ShownError>(_dialogs.Shown[1]));
        Assert.Equal(original, Head());
        Assert.Empty(await BackupsAsync());
    }

    [Fact]
    public async Task UndoReword_Confirmed_RestoresOriginalCommit()
    {
        StartOneCommit();
        await OpenAsync();
        var original = Head();
        var commit = await SelectCommitAsync("HEAD");
        _dialogs.Answer("First rewritten");
        _dialogs.Answer(new ConfirmOptionResult(true, true));

        await _flow.RewordAsync(_tab, commit);

        Assert.Equal(original, Head());
        Assert.Equal(["First"], Subjects());
        Assert.Equal(2, _dialogs.Shown.Count);
        Assert.Equal(2, (await BackupsAsync()).Count);
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task UndoAfterNewCommit_AsksDangerousConfirmAndRestoresBackup()
    {
        StartOneCommit();
        await OpenAsync();
        var original = Head();
        var commit = await SelectCommitAsync("HEAD");
        _dialogs.Answer("First rewritten");
        _dialogs.AnswerAsync(new ConfirmOptionResult(true, true), async () =>
        {
            _repo.WriteFile("b.txt", "new\n");
            _repo.Commit("New commit");
        });
        _dialogs.Answer(new ConfirmOptionResult(true, true));

        await _flow.RewordAsync(_tab, commit);

        var undoRequest = Assert.IsType<ConfirmOptionRequest>(_dialogs.Shown[1]);
        Assert.Equal("Reword commit", undoRequest.Title);
        Assert.False(undoRequest.Dangerous);
        var resetRequest = Assert.IsType<ConfirmOptionRequest>(_dialogs.Shown[2]);
        Assert.Equal("Undo history edit", resetRequest.Title);
        Assert.Equal("There are new commits or changes since the rewrite.", resetRequest.Question);
        Assert.Equal("Reset hard to the backup? New commits stay in a new backup.", resetRequest.Detail);
        Assert.Equal(("Undo", true), (resetRequest.ConfirmText, resetRequest.Dangerous));
        Assert.Null(resetRequest.Option);
        Assert.Equal(original, Head());
        Assert.Equal(["First"], Subjects());
        Assert.Equal(2, (await BackupsAsync()).Count);
    }

    [Fact]
    public async Task Fixup_Cancelled_ChangesNothingAndSavesNothing()
    {
        CreateThreeCommits();
        await OpenAsync();
        var original = Head();
        var commit = await SelectCommitAsync("HEAD");
        var settings = ReadSettings();
        _dialogs.Answer(false);

        await _flow.FixupAsync(_tab, commit);

        Assert.Equal(
            new ConfirmRequest(
                "Fixup with previous",
                $"Squash commit {commit.ShortSha} '{commit.Subject}' into its previous commit?",
                "The previous commit message is kept.",
                "Fixup",
                Dangerous: false),
            Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown)));
        Assert.Equal(original, Head());
        Assert.Equal(["First", "Second", "Third"], Subjects());
        Assert.Empty(await BackupsAsync());
        Assert.False(_tab.Progress.IsVisible);
        Assert.Equal(settings, ReadSettings());
    }

    [Fact]
    public async Task Fixup_Confirmed_SquashesIntoPreviousAndCreatesBackup()
    {
        CreateThreeCommits();
        await OpenAsync();
        var original = Head();
        var commit = await SelectCommitAsync("HEAD");
        _dialogs.Answer(true);
        _dialogs.Answer(new ConfirmOptionResult(false, true));

        await _flow.FixupAsync(_tab, commit);

        Assert.Equal(["First", "Second"], Subjects());
        Assert.Equal("two\n", ReadFile("b.txt"));
        Assert.Equal("three\n", ReadFile("c.txt"));
        Assert.NotEqual(original, Head());
        var backup = Assert.Single(await BackupsAsync());
        Assert.Equal(original, backup.Sha);
        var undoRequest = Assert.IsType<ConfirmOptionRequest>(_dialogs.Shown[1]);
        Assert.Equal("Fixup commit", undoRequest.Title);
        Assert.Equal($"Fixup commit completed. Undo the rewrite and return to {backup.ShortSha}?", undoRequest.Question);
        Assert.Equal($"Fixup commit completed. Backup: {backup.RefName}", _main.StatusMessage);
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task Fixup_RootCommit_ShowsHintAndChangesNothing()
    {
        StartOneCommit();
        await OpenAsync();
        var original = Head();
        var commit = await SelectCommitAsync("HEAD");
        _dialogs.Answer(FakeDialogs.Close);

        await _flow.FixupAsync(_tab, commit);

        Assert.Equal(
            new ShownError("Fixup with previous", DisabledActionRules.FixupRootCommitHint),
            Assert.IsType<ShownError>(Assert.Single(_dialogs.Shown)));
        Assert.Equal(original, Head());
        Assert.Empty(await BackupsAsync());
    }

    [Fact]
    public async Task Drop_Cancelled_ChangesNothingAndSavesNothing()
    {
        CreateThreeCommits();
        await OpenAsync();
        var original = Head();
        var commit = await SelectCommitAsync("HEAD~1");
        var settings = ReadSettings();
        _dialogs.Answer(false);

        await _flow.DropAsync(_tab, commit);

        var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(("Drop commit", $"Drop commit {commit.ShortSha} 'Second'?", "Files changed by this commit:", "Drop commit", true),
            (request.Title, request.Question, request.Detail, request.ConfirmText, request.Dangerous));
        Assert.Equal(["b.txt"], request.Items);
        Assert.Equal(original, Head());
        Assert.Equal(["First", "Second", "Third"], Subjects());
        Assert.Empty(await BackupsAsync());
        Assert.False(_tab.Progress.IsVisible);
        Assert.Equal(settings, ReadSettings());
    }

    [Fact]
    public async Task Drop_Confirmed_RemovesCommitAndCreatesBackup()
    {
        CreateThreeCommits();
        await OpenAsync();
        var original = Head();
        var commit = await SelectCommitAsync("HEAD~1");
        _dialogs.Answer(true);
        _dialogs.Answer(new ConfirmOptionResult(false, true));

        await _flow.DropAsync(_tab, commit);

        Assert.Equal(["First", "Third"], Subjects());
        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, "b.txt")));
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "c.txt")));
        var backup = Assert.Single(await BackupsAsync());
        Assert.Equal(original, backup.Sha);
        var undoRequest = Assert.IsType<ConfirmOptionRequest>(_dialogs.Shown[1]);
        Assert.Equal("Drop commit", undoRequest.Title);
        Assert.Equal($"Drop commit completed. Undo the rewrite and return to {backup.ShortSha}?", undoRequest.Question);
        Assert.Equal($"Drop commit completed. Backup: {backup.RefName}", _main.StatusMessage);
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task Drop_Conflict_ShowsConflictErrorAndKeepsBackup()
    {
        _repo.WriteFile("file.txt", "base\n");
        _repo.Commit("Base");
        _repo.WriteFile("file.txt", "one\n");
        _repo.Commit("One");
        _repo.WriteFile("file.txt", "two\n");
        _repo.Commit("Two");
        await OpenAsync();
        var original = Head();
        var commit = await SelectCommitAsync("HEAD~1");
        _dialogs.Answer(true);
        _dialogs.Answer(FakeDialogs.Close);

        await _flow.DropAsync(_tab, commit);

        Assert.IsType<ConfirmRequest>(_dialogs.Shown[0]);
        Assert.Equal(
            new ShownError(
                "History rewrite conflict",
                "The rebase stopped with conflicts. Resolve them and press Continue or Abort in the banner."),
            Assert.IsType<ShownError>(_dialogs.Shown[1]));
        Assert.Equal(RepoState.Rebasing, await new StatusParser(_repo.Runner).ReadStateAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(original, Assert.Single(await BackupsAsync()).Sha);
    }

    [Fact]
    public async Task Backups_TabClosedDuringTheLoad_StopsTheReadsAndShowsNoDialog()
    {
        StartOneCommit();
        await OpenAsync();
        await new RewriteOps(_repo.Runner).CreateBackupAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var gate = new TaskCompletionSource();
        _tab.Session.Runner.StartGate = gate.Task;
        var load = _tab.GetRewriteBackupsAsync();
        var open = _flow.OpenBackupsAsync(_tab);

        _main.CloseTab(_tab);
        gate.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open);
        Assert.Empty(_dialogs.Shown);
    }

    [Fact]
    public async Task Backups_Cancelled_ChangesNothingAndSavesNothing()
    {
        StartOneCommit();
        await OpenAsync();
        var backup = await new RewriteOps(_repo.Runner).CreateBackupAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var settings = ReadSettings();
        _dialogs.Answer(null);

        await _flow.OpenBackupsAsync(_tab);

        var request = Assert.IsType<RewriteBackupsDialogRequest>(Assert.Single(_dialogs.Shown));
        var listed = Assert.Single(request.Backups);
        Assert.Equal(backup.RefName, listed.RefName);
        Assert.Equal(["main"], request.LocalBranches);
        Assert.Null(request.OperationReason);
        Assert.Null(await request.ReadOperationReason());
        Assert.Single(await BackupsAsync());
        Assert.False(_tab.Progress.IsVisible);
        Assert.Equal(settings, ReadSettings());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Backups_Delete_CancelKeepsAndConfirmDeletes(bool confirm)
    {
        StartOneCommit();
        await OpenAsync();
        await new RewriteOps(_repo.Runner).CreateBackupAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var backup = Assert.Single(await _tab.GetRewriteBackupsAsync());
        var settings = ReadSettings();
        _dialogs.Answer(new RewriteBackupsDialogResult(RewriteBackupActionKind.Delete, [backup]));
        _dialogs.Answer(confirm);

        await _flow.OpenBackupsAsync(_tab);

        Assert.Equal(
            new ConfirmRequest(
                "Delete backup",
                $"Delete backup {backup.ShortSha} ({backup.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss})?",
                null,
                "Delete",
                Dangerous: true),
            Assert.IsType<ConfirmRequest>(_dialogs.Shown[1]));
        Assert.Equal(confirm ? 0 : 1, (await BackupsAsync()).Count);
        Assert.False(_tab.Progress.IsVisible);
        Assert.Equal(settings, ReadSettings());
    }

    [Fact]
    public async Task Backups_DeleteOld_ListsItemsAndDeletesSelectedBackups()
    {
        StartOneCommit();
        await OpenAsync();
        var operations = new RewriteOps(_repo.Runner);
        await operations.CreateBackupAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        await operations.CreateRefBackupAsync(_repo.RepoPath, BackupKind.Branch, Head(), "feature/a", TestContext.Current.CancellationToken);
        var listed = await _tab.GetRewriteBackupsAsync();
        Assert.Equal(2, listed.Count);
        _dialogs.Answer(new RewriteBackupsDialogResult(RewriteBackupActionKind.DeleteOld, listed));
        _dialogs.Answer(true);

        await _flow.OpenBackupsAsync(_tab);

        var request = Assert.IsType<ConfirmRequest>(_dialogs.Shown[1]);
        Assert.Equal(("Delete old backups", "Delete 2 backups older than 30 days?", "Commits that only these backups keep can be lost when git cleans up the repository.", "Delete", true),
            (request.Title, request.Question, request.Detail, request.ConfirmText, request.Dangerous));
        var expected = listed.Select(backup =>
            $"{(backup.Kind == BackupKind.Head ? backup.Branch : $"{RewriteBackupText.KindText(backup)}: {backup.Branch}")}  {backup.ShortSha}  {backup.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm}").ToList();
        Assert.Equal(expected, request.Items);
        Assert.Contains(expected, item => item.StartsWith("Branch deleted: feature/a  ", StringComparison.Ordinal));
        Assert.Empty(await BackupsAsync());
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task Backups_RestoreBranch_RestoresDeletedBranch()
    {
        StartOneCommit();
        _repo.Run("switch", "--quiet", "-c", "feature/a");
        _repo.WriteFile("b.txt", "branch\n");
        _repo.Commit("Branch commit");
        _repo.Checkout("main");
        await OpenAsync();
        var tip = _repo.Run("rev-parse", "feature/a").StandardOutput.Trim();
        await new BranchOps(_repo.Runner).DeleteAsync(_repo.RepoPath, "feature/a", force: true, cancellationToken: TestContext.Current.CancellationToken);
        var backup = Assert.Single(await _tab.GetRewriteBackupsAsync());
        _dialogs.Answer(new RewriteBackupsDialogResult(RewriteBackupActionKind.Restore, [backup]));

        await _flow.OpenBackupsAsync(_tab);

        Assert.Equal(tip, _repo.Run("rev-parse", "refs/heads/feature/a").StandardOutput.Trim());
        Assert.Equal("Restored branch feature/a.", _main.StatusMessage);
        Assert.Single(_dialogs.Shown);
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task Backups_RestoreStash_RestoresDroppedStash()
    {
        StartOneCommit();
        await OpenAsync();
        var stashes = new StashOps(_repo.Runner);
        _repo.WriteFile("a.txt", "local edit\n");
        await stashes.CreateAsync(_repo.RepoPath, "work in progress", cancellationToken: TestContext.Current.CancellationToken);
        var entry = Assert.Single(await stashes.ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
        await stashes.DropAsync(_repo.RepoPath, entry.RefName, expectedSha: entry.Sha, cancellationToken: TestContext.Current.CancellationToken);
        var backup = Assert.Single(await _tab.GetRewriteBackupsAsync(), item => item.Kind == BackupKind.Stash);
        _dialogs.Answer(new RewriteBackupsDialogResult(RewriteBackupActionKind.Restore, [backup]));

        await _flow.OpenBackupsAsync(_tab);

        var restored = Assert.Single(await stashes.ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(entry.Sha, restored.Sha);
        Assert.Equal($"Restored the stash \"{backup.Branch}\".", _main.StatusMessage);
        Assert.Single(_dialogs.Shown);
        Assert.False(_tab.Progress.IsVisible);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Backups_RestoreHead_StashesOrDiscardsLocalChanges(bool optionChecked)
    {
        StartOneCommit();
        await OpenAsync();
        var backup = await new RewriteOps(_repo.Runner).CreateBackupAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        _repo.WriteFile("b.txt", "second\n");
        _repo.Commit("Second");
        _repo.WriteFile("a.txt", "local edit\n");
        var listed = Assert.Single(await _tab.GetRewriteBackupsAsync(), item => item.Kind == BackupKind.Head);
        _dialogs.Answer(new RewriteBackupsDialogResult(RewriteBackupActionKind.Restore, [listed]));
        _dialogs.Answer(new ConfirmOptionResult(true, optionChecked));

        await _flow.OpenBackupsAsync(_tab);

        var request = Assert.IsType<ConfirmOptionRequest>(_dialogs.Shown[1]);
        Assert.Equal("Restore backup", request.Title);
        Assert.Equal(
            $"Reset the current branch and working tree to backup {listed.ShortSha} ({listed.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss})?",
            request.Question);
        Assert.Null(request.Detail);
        Assert.Equal(("Restore", true), (request.ConfirmText, request.Dangerous));
        Assert.Empty(request.Items!);
        Assert.Equal(StashBeforeResetOption, request.Option);
        Assert.Null(request.BlockedReason);
        Assert.NotNull(request.ReadBlockedReason);
        Assert.Null(await request.ReadBlockedReason!(true));
        Assert.Null(await request.ReadBlockedReason!(false));
        Assert.Equal(backup.Sha, Head());
        Assert.Equal("one\n", ReadFile("a.txt"));
        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, "b.txt")));
        var stashes = await new StashOps(_repo.Runner).ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken);
        Assert.Equal(optionChecked ? 1 : 0, stashes.Count);
        if (optionChecked)
        {
            Assert.StartsWith("Your local changes are in the stash \"", _main.StatusMessage, StringComparison.Ordinal);
        }

        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task Backups_RestoreHead_Cancelled_KeepsHeadAndChanges()
    {
        StartOneCommit();
        await OpenAsync();
        await new RewriteOps(_repo.Runner).CreateBackupAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        _repo.WriteFile("b.txt", "second\n");
        _repo.Commit("Second");
        var head = Head();
        _repo.WriteFile("a.txt", "local edit\n");
        var backup = Assert.Single(await _tab.GetRewriteBackupsAsync(), item => item.Kind == BackupKind.Head);
        var settings = ReadSettings();
        _dialogs.Answer(new RewriteBackupsDialogResult(RewriteBackupActionKind.Restore, [backup]));
        _dialogs.Answer(new ConfirmOptionResult(false, true));

        await _flow.OpenBackupsAsync(_tab);

        Assert.Equal(head, Head());
        Assert.Equal("local edit\n", ReadFile("a.txt"));
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "b.txt")));
        Assert.Empty(await new StashOps(_repo.Runner).ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.False(_tab.Progress.IsVisible);
        Assert.Equal(settings, ReadSettings());
    }

    [Fact]
    public async Task Backups_RestoreDiscard_CancelKeepsFilesAndRefs()
    {
        StartOneCommit();
        _repo.WriteFile("a.txt", "edited\n");
        var operations = new RewriteOps(_repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(_repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        _repo.WriteFile("a.txt", "newer\n");
        await OpenAsync();
        var settings = ReadSettings();
        var status = _main.StatusMessage;
        var listed = Assert.Single(await _tab.GetRewriteBackupsAsync(), item => item.Kind == BackupKind.Discard);
        _dialogs.Answer(new RewriteBackupsDialogResult(RewriteBackupActionKind.Restore, [listed]));
        _dialogs.Answer(false);

        await _flow.OpenBackupsAsync(_tab);

        var request = Assert.IsType<ConfirmRequest>(_dialogs.Shown[1]);
        Assert.Equal("Restore backup", request.Title);
        Assert.Equal(
            $"Restore 1 file from backup {listed.ShortSha} ({listed.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss})?",
            request.Question);
        Assert.Contains("replaced", request.Detail);
        Assert.Contains("backup", request.Detail);
        Assert.Equal(("Restore", true), (request.ConfirmText, request.Dangerous));
        Assert.Equal(["a.txt"], request.Items);
        Assert.Equal("newer\n", ReadFile("a.txt"));
        Assert.Single(await BackupsAsync());
        Assert.Equal(settings, ReadSettings());
        Assert.Equal(status, _main.StatusMessage);
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task Backups_RestoreDiscard_ConfirmedRestoresFilesAndCreatesSafetyBackup()
    {
        StartOneCommit();
        _repo.WriteFile("a.txt", "edited\n");
        var operations = new RewriteOps(_repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(_repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        _repo.WriteFile("a.txt", "newer\n");
        _repo.WriteFile("keep.txt", "keep\n");
        await OpenAsync();
        var settings = ReadSettings();
        var listed = Assert.Single(await _tab.GetRewriteBackupsAsync(), item => item.Kind == BackupKind.Discard);
        _dialogs.Answer(new RewriteBackupsDialogResult(RewriteBackupActionKind.Restore, [listed]));
        _dialogs.Answer(true);

        await _flow.OpenBackupsAsync(_tab);

        Assert.IsType<ConfirmRequest>(_dialogs.Shown[1]);
        Assert.Equal("edited\n", ReadFile("a.txt"));
        Assert.Equal("keep\n", ReadFile("keep.txt"));
        Assert.Equal($"Restored 1 file from backup {listed.ShortSha}.", _main.StatusMessage);
        var backups = await BackupsAsync();
        Assert.Equal(2, backups.Count);
        Assert.All(backups, item => Assert.Equal(BackupKind.Discard, item.Kind));
        var safety = Assert.Single(backups, item => item.RefName != listed.RefName);
        Assert.Equal("newer\n", _repo.Run("show", $"{safety.RefName}:a.txt").StandardOutput.ReplaceLineEndings("\n"));
        Assert.Equal(settings, ReadSettings());
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task Backups_DeleteOld_ListsAndDeletesDiscardBackups()
    {
        StartOneCommit();
        _repo.WriteFile("a.txt", "edited\n");
        await new RewriteOps(_repo.Runner).CreateDiscardBackupAsync(_repo.RepoPath, ["a.txt"], cancellationToken: TestContext.Current.CancellationToken);
        await OpenAsync();
        var listed = Assert.Single(await _tab.GetRewriteBackupsAsync(), item => item.Kind == BackupKind.Discard);
        _dialogs.Answer(new RewriteBackupsDialogResult(RewriteBackupActionKind.DeleteOld, [listed]));
        _dialogs.Answer(true);

        await _flow.OpenBackupsAsync(_tab);

        var request = Assert.IsType<ConfirmRequest>(_dialogs.Shown[1]);
        Assert.Contains(
            $"Discarded edits: main  {listed.ShortSha}  {listed.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm}",
            request.Items!);
        Assert.Empty(await BackupsAsync());
        Assert.False(_tab.Progress.IsVisible);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Backups_RestoreHead_CommitsPushedWhileTheDialogIsOpen_WarnsBeforeTheReset(bool confirm)
    {
        StartOneCommit();
        await OpenAsync();
        var backup = await new RewriteOps(_repo.Runner).CreateBackupAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var listed = Assert.Single(await _tab.GetRewriteBackupsAsync());
        _dialogs.Answer(new RewriteBackupsDialogResult(RewriteBackupActionKind.Restore, [listed]));
        _dialogs.Answer(new ConfirmOptionResult(true, true), () =>
        {
            _repo.WriteFile("b.txt", "second\n");
            _repo.Commit("Second");
            Publish("HEAD");
            _repo.WriteFile("c.txt", "third\n");
            _repo.Commit("Not pushed");
        });
        _dialogs.Answer(confirm);

        await _flow.OpenBackupsAsync(_tab);

        var warning = Assert.IsType<ConfirmRequest>(_dialogs.Shown[2]);
        Assert.Equal(
            ("Restore backup", "The reset removes 1 commit that is already on a remote. Continue?", "Restore", true),
            (warning.Title, warning.Question, warning.ConfirmText, warning.Dangerous));
        Assert.Equal(
            "The remote keeps it. If you pushed this branch with it, git refuses the next normal push.",
            warning.Detail);
        Assert.Equal([$"{Sha("refs/remotes/origin/main")[..7]} Second"], warning.Items);
        Assert.Equal(confirm ? ["First"] : ["First", "Second", "Not pushed"], Subjects());
        Assert.Equal(confirm ? 2 : 1, (await BackupsAsync()).Count);
        Assert.Equal(backup.Sha, Sha("HEAD~" + (confirm ? 0 : 2)));
    }

    [Fact]
    public async Task Backups_RestoreHead_MorePushedWhileTheWarningIsOpen_AsksAgain()
    {
        StartOneCommit();
        await OpenAsync();
        await new RewriteOps(_repo.Runner).CreateBackupAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        _repo.WriteFile("b.txt", "second\n");
        _repo.Commit("Second");
        Publish("HEAD");
        var listed = Assert.Single(await _tab.GetRewriteBackupsAsync());
        _dialogs.Answer(new RewriteBackupsDialogResult(RewriteBackupActionKind.Restore, [listed]));
        _dialogs.Answer(new ConfirmOptionResult(true, true));
        _dialogs.Answer(true, () =>
        {
            _repo.WriteFile("c.txt", "third\n");
            _repo.Commit("Third");
            Publish("HEAD");
        });
        _dialogs.Answer(false);

        await _flow.OpenBackupsAsync(_tab);

        var warning = Assert.IsType<ConfirmRequest>(_dialogs.Shown[3]);
        Assert.Equal("The reset removes 2 commits that are already on a remote. Continue?", warning.Question);
        Assert.Equal(
            "The remote keeps them. If you pushed this branch with them, git refuses the next normal push.",
            warning.Detail);
        Assert.Equal(["First", "Second", "Third"], Subjects());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UndoReword_PushedWhileTheDialogIsOpen_WarnsBeforeTheReset(bool confirm)
    {
        StartOneCommit();
        await OpenAsync();
        var original = Head();
        var commit = await SelectCommitAsync("HEAD");
        _dialogs.Answer("First rewritten");
        _dialogs.Answer(new ConfirmOptionResult(true, true), () => Publish("HEAD"));
        _dialogs.Answer(confirm);

        await _flow.RewordAsync(_tab, commit);

        var warning = Assert.IsType<ConfirmRequest>(_dialogs.Shown[2]);
        Assert.Equal(("Undo history edit", "Undo", true), (warning.Title, warning.ConfirmText, warning.Dangerous));
        Assert.Equal([$"{Sha("refs/remotes/origin/main")[..7]} First rewritten"], warning.Items);
        Assert.Equal(confirm ? ["First"] : ["First rewritten"], Subjects());
        Assert.Equal(confirm, Head() == original);
    }

    [Fact]
    public async Task RebaseInteractively_Cancelled_ChangesNothing()
    {
        CreateThreeCommits();
        await OpenAsync();
        var original = Head();
        var settings = ReadSettings();
        _dialogs.Answer(null);

        await _flow.RebaseInteractivelyAsync(_tab, await SelectCommitAsync("HEAD~1"));

        var request = Assert.IsType<InteractiveRebaseDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(["Third", "Second"], request.ViewModel.Items.Select(item => item.Subject));
        Assert.Null(request.ViewModel.PublishedWarning);
        Assert.Equal(original, Head());
        Assert.Empty(await BackupsAsync());
        Assert.Equal(settings, ReadSettings());
    }

    [Fact]
    public async Task RebaseInteractively_PublishedCommits_TurnsOnForcePushUntilUndo()
    {
        CreateThreeCommits();
        _repo.Run("remote", "add", "origin", "https://example.com/repo.git");
        Publish("HEAD");
        _repo.Run("config", "branch.main.remote", "origin");
        _repo.Run("config", "branch.main.merge", "refs/heads/main");
        _repo.Run("branch", "-M", "main");
        await OpenAsync();
        var original = Head();
        RebasePlan plan = new(Sha("HEAD~2"), [new(Sha("HEAD"), RebaseAction.Pick), new(Sha("HEAD~1"), RebaseAction.Fixup, "Both")]);
        Assert.False(await _main.PushedRebases.NeedsForcePushAsync(_tab, "main"));
        _dialogs.Answer(plan);
        _dialogs.Answer(new ConfirmOptionResult(false, true));

        await _flow.RebaseInteractivelyAsync(_tab, null);

        Assert.Equal(
            "3 of these commits are already on origin/main. If the rebase changes them, you must force push.",
            ((InteractiveRebaseDialogRequest)_dialogs.Shown[0]).ViewModel.PublishedWarning);
        Assert.Equal(["First", "Both"], Subjects());
        var backup = Assert.Single(await BackupsAsync());
        Assert.Equal(original, backup.Sha);
        Assert.Equal($"Rebased 2 commits. Force push needed. Backup: {backup.RefName}", _main.StatusMessage);
        Assert.Equal(Head(), _tab.CommitDetails.SelectedCommit?.Sha);
        Assert.True(await _main.PushedRebases.NeedsForcePushAsync(_tab, "main"));
        Assert.False(await _main.PushedRebases.NeedsForcePushAsync(_tab, "other"));

        // A commit of another person on the remote: the option must not start turned on.
        var foreign = _repo.Run("commit-tree", "-p", original, "-m", "Foreign", $"{original}^{{tree}}").StandardOutput.Trim();
        Publish(foreign);
        await _tab.RefreshStatusAsync(TestContext.Current.CancellationToken);
        Assert.False(await _main.PushedRebases.NeedsForcePushAsync(_tab, "main"));
    }

    [Fact]
    public async Task RebaseInteractively_OnlyLocalCommitsChange_NeedsNoForcePush()
    {
        CreateThreeCommits();
        _repo.Run("remote", "add", "origin", "https://example.com/repo.git");
        Publish("HEAD~1");
        _repo.WriteFile("a.txt", "staged\n");
        _repo.Run("add", "a.txt");
        await OpenAsync();
        _dialogs.Answer(new RebasePlan(
            null, [new(Sha("HEAD~2"), RebaseAction.Pick), new(Sha("HEAD~1"), RebaseAction.Pick), new(Sha("HEAD"), RebaseAction.Pick, "New")]));
        _dialogs.Answer(new ConfirmOptionResult(false, true));

        await _flow.RebaseInteractivelyAsync(_tab, null);

        Assert.Null(_tab.Progress.Error);
        Assert.Equal(["First", "Second", "New"], Subjects());
        Assert.Equal(Sha("refs/remotes/origin/main"), Sha("HEAD~1"));
        Assert.StartsWith("Rebased 3 commits. Backup:", _main.StatusMessage);
        var viewModel = ((InteractiveRebaseDialogRequest)_dialogs.Shown[0]).ViewModel;
        Assert.NotNull(viewModel.StagedWarning);
        Assert.Contains(viewModel.StagedWarning, viewModel.Warnings);
        Assert.Equal("staged\n", ReadFile("a.txt"));
    }

    [Fact]
    public async Task RebaseInteractively_DuringOperation_ShowsReason()
    {
        CreateThreeCommits();
        await OpenAsync();
        _repo.Run("update-ref", "CHERRY_PICK_HEAD", "HEAD");
        _dialogs.Answer(FakeDialogs.Close);

        await _flow.RebaseInteractivelyAsync(_tab, null);

        Assert.Equal("Interactive rebase", Assert.IsType<ShownError>(Assert.Single(_dialogs.Shown)).Title);
    }

    private void Publish(string revision) => _repo.Run("update-ref", "refs/remotes/origin/main", revision);

    private string Sha(string revision) => _repo.Run("rev-parse", revision).StandardOutput.Trim();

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
        _flow = new RewriteFlow(_main, _main.Operations, _dialogs, (_, _) => { }, AppExecutableLocator.Locate);
        await _tab.LoadHistoryAsync();
    }

    private void StartOneCommit() =>
        SharedStart.CopyTo(_repo, $"{nameof(RewriteFlowGitTests)} one", start =>
        {
            start.WriteFile("a.txt", "one\n");
            start.Commit("First");
        });

    private void CreateThreeCommits() =>
        SharedStart.CopyTo(_repo, $"{nameof(RewriteFlowGitTests)} three", start =>
        {
            start.WriteFile("a.txt", "one\n");
            start.Commit("First");
            start.WriteFile("b.txt", "two\n");
            start.Commit("Second");
            start.WriteFile("c.txt", "three\n");
            start.Commit("Third");
        });

    private async Task<HistoryRow> SelectCommitAsync(string revision)
    {
        var sha = _repo.Run("rev-parse", revision).StandardOutput.Trim();
        await _tab.LoadHistoryAsync();
        await _tab.SelectCommitByShaAsync(sha);
        return Assert.IsType<HistoryRow>(_tab.CommitDetails.SelectedCommit);
    }

    private string Head() => _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

    private string[] Subjects() =>
        _repo.Run("log", "--reverse", "--format=%s").StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    private async Task<IReadOnlyList<RewriteBackup>> BackupsAsync() =>
        await new RewriteOps(_repo.Runner).ListBackupsAsync(_repo.RepoPath);

    private string ReadFile(string path) =>
        File.ReadAllText(Path.Combine(_repo.RepoPath, path)).ReplaceLineEndings("\n");

    private string ReadSettings() => File.ReadAllText(_store.SettingsPath);
}
