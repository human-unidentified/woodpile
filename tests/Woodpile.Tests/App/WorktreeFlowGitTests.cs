using System.Collections.Concurrent;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class WorktreeFlowGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-worktree-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public WorktreeFlowGitTests()
    {
        SharedStart.CopyTo(_repo, nameof(WorktreeFlowGitTests), repo =>
        {
            repo.WriteFile("base.txt", "base");
            repo.Commit("Base commit");
        });
    }

    private string WorktreePath => Path.Combine(_repo.RepoPath, ".worktrees", "feature");

    public void Dispose()
    {
        foreach (var tab in _main?.Tabs.ToList() ?? [])
        {
            tab.Dispose();
        }

        _tab?.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public Task CancelledCreate_AddsNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await _tab.RefreshStatusAsync();
        _dialogs.Answer(null);

        await _main.Worktree.CreateAsync(_tab);

        var request = Assert.IsType<WorktreeCreateDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(["main"], request.LocalBranches);
        Assert.Equal("main", request.CurrentBranch);
        Assert.False(Directory.Exists(WorktreePath));
        Assert.Equal(string.Empty, _tab.Progress.Title);
    });

    [Fact]
    public Task CreateRequest_OnDetachedHead_HasNoCurrentBranch() => UiThread.Run(async () =>
    {
        _repo.Run("checkout", "--quiet", "--detach");
        await OpenAsync();
        await _tab.RefreshStatusAsync();
        _dialogs.Answer(null);

        await _main.Worktree.CreateAsync(_tab);

        var request = Assert.IsType<WorktreeCreateDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Null(request.CurrentBranch);
        Assert.Equal(["main"], request.LocalBranches);
        Assert.False(Directory.Exists(WorktreePath));
    });

    [Fact]
    public Task CreateRequest_ValidatesNewBranchNamesInGit() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _dialogs.Answer(null);

        await _main.Worktree.CreateAsync(_tab);

        var request = Assert.IsType<WorktreeCreateDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.NotNull(request.ValidateName);
        Assert.True(await request.ValidateName!("feature/demo", CancellationToken.None));
        Assert.False(await request.ValidateName!("bad..name", CancellationToken.None));
        Assert.False(await request.ValidateName!("bad name", CancellationToken.None));
    });

    [Fact]
    public Task ConfirmedCreate_AddsTheWorktreeWithItsLabelsAndOpensItsTab() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var statuses = RecordStatuses();
        _dialogs.Answer(new WorktreeCreateDialogResult("feature", false, "main", "agent", "A task", false, false));

        await _main.Worktree.CreateAsync(_tab);

        Assert.True(File.Exists(Path.Combine(WorktreePath, "base.txt")));
        Assert.Equal("A task", _repo.Run("config", "branch.feature.description").StandardOutput.Trim());
        Assert.Equal(2, _main.Tabs.Count);
        Assert.Null(_tab.Progress.Error);
        Assert.Contains(statuses, status => status.StartsWith("Worktree created: ", StringComparison.Ordinal));
    });

    [Fact]
    public Task FailedCreate_KeepsTheErrorInTheSheet() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _dialogs.Answer(new WorktreeCreateDialogResult("feature", false, "no-such-commit", "", "", false, false));

        await _main.Worktree.CreateAsync(_tab);

        Assert.False(Directory.Exists(WorktreePath));
        Assert.NotNull(_tab.Progress.Error);
        Assert.Equal("Creating worktree", _tab.Progress.Title);
        Assert.Single(_main.Tabs);
    });

    [Fact]
    public Task CancelledDelete_KeepsTheWorktree() => UiThread.Run(async () =>
    {
        AddWorktree();
        await OpenAsync();
        _dialogs.Answer(null);

        await _main.Worktree.DeleteAsync(_tab, Item());

        var request = Assert.IsType<DeleteWorktreeDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(("feature", "main", true), (request.BranchName, request.BaseBranch, request.BranchMerged));
        Assert.True(Directory.Exists(WorktreePath));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ConfirmedDelete_RemovesTheWorktreeAndTheChosenBranch(bool deleteBranch) => UiThread.Run(async () =>
    {
        AddWorktree();
        await OpenAsync();
        _dialogs.Answer(new DeleteWorktreeDialogResult(Force: false, DeleteBranch: deleteBranch));

        await _main.Worktree.DeleteAsync(_tab, Item());

        Assert.False(Directory.Exists(WorktreePath));
        Assert.Equal(!deleteBranch, _repo.Run("branch", "--list", "feature").StandardOutput.Trim().Length > 0);
    });

    [Fact]
    public Task FileWrittenWhileTheDeleteQuestionIsOpen_KeepsTheWorktreeAlsoWithForce() => UiThread.Run(async () =>
    {
        AddWorktree();
        await OpenAsync();
        var file = Path.Combine(WorktreePath, "late.txt");
        _dialogs.Answer(new DeleteWorktreeDialogResult(Force: true, DeleteBranch: true), () => File.WriteAllText(file, "late"));

        await _main.Worktree.DeleteAsync(_tab, Item());

        Assert.True(File.Exists(file));
        Assert.StartsWith("Nothing was deleted. Files in this worktree changed", _tab.Progress.Error);
        Assert.NotEmpty(_repo.Run("branch", "--list", "feature").StandardOutput.Trim());
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task FileInUninitializedSubmodule_RefusesDeletion(bool late, bool force) => UiThread.Run(async () =>
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        _repo.Run("submodule", "--quiet", "add", child.RepoPath, "lib");
        _repo.Commit("Add submodule");
        AddWorktree();
        var file = Path.Combine(WorktreePath, "lib", "keep.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if (!late)
        {
            File.WriteAllText(file, "original bytes");
        }
        await OpenAsync();
        if (late)
        {
            _dialogs.Answer(new DeleteWorktreeDialogResult(force, DeleteBranch: true), () => File.WriteAllText(file, "original bytes"));
        }
        else
        {
            _dialogs.Answer(FakeDialogs.Close);
        }

        await _main.Worktree.DeleteAsync(_tab, Item());

        Assert.Equal("original bytes", File.ReadAllText(file));
        Assert.True(IsRegistered());
        Assert.NotEmpty(_repo.Run("branch", "--list", "feature").StandardOutput.Trim());
        if (late)
        {
            Assert.Contains("lib", _tab.Progress.Error);
        }
        else
        {
            Assert.Contains("lib", Assert.IsType<ShownError>(Assert.Single(_dialogs.Shown)).Message);
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SubmoduleWithAGitFileToNowhere_AndNothingElse_IsDeleted(bool initialized) => UiThread.Run(async () =>
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        BreakSubmodule(child, initialized);
        await OpenAsync();
        _dialogs.Answer(new DeleteWorktreeDialogResult(Force: true, DeleteBranch: false));

        await _main.Worktree.DeleteAsync(_tab, Item());

        var request = Assert.IsType<DeleteWorktreeDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.True(request.HasSubmoduleRemains || request.Submodules.Count > 0);
        Assert.False(Directory.Exists(WorktreePath));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SubmoduleWithAGitFileToNowhere_AndAFile_RefusesDeletion(bool late) => UiThread.Run(async () =>
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        BreakSubmodule(child, initialized: false);
        var file = Path.Combine(WorktreePath, "lib", "keep.txt");
        if (!late)
        {
            File.WriteAllText(file, "keep");
        }

        await OpenAsync();
        if (late)
        {
            _dialogs.Answer(new DeleteWorktreeDialogResult(Force: true, DeleteBranch: false), () => File.WriteAllText(file, "keep"));
        }
        else
        {
            _dialogs.Answer(FakeDialogs.Close);
        }

        await _main.Worktree.DeleteAsync(_tab, Item());

        Assert.Equal("keep", File.ReadAllText(file));
        Assert.True(IsRegistered());
        Assert.Contains("lib", late ? _tab.Progress.Error : Assert.IsType<ShownError>(Assert.Single(_dialogs.Shown)).Message);
    });

    [Theory]
    [InlineData(false, "has no .git file")]
    [InlineData(true, "holds another git repository")]
    public Task FolderThatIsNotTheWorktree_IsNotDeleted(bool repository, string reason) => UiThread.Run(async () =>
    {
        AddWorktree();
        TestDirectory.Delete(WorktreePath);
        Directory.CreateDirectory(WorktreePath);
        var file = Path.Combine(WorktreePath, "keep.txt");
        File.WriteAllText(file, "keep");
        if (repository)
        {
            _repo.Run("init", "--quiet", WorktreePath);
        }

        await OpenAsync();
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Worktree.DeleteAsync(_tab, Item());

        var error = Assert.IsType<ShownError>(Assert.Single(_dialogs.Shown));
        Assert.StartsWith("Nothing was deleted.", error.Message);
        Assert.Contains(reason, error.Message);
        Assert.True(File.Exists(file));
        Assert.True(IsRegistered());
    });

    [Fact]
    public Task FolderThatIsBackWhileTheDeleteQuestionIsOpen_IsNotDeleted() => UiThread.Run(async () =>
    {
        AddWorktree();
        File.WriteAllText(Path.Combine(_repo.RepoPath, ".git", "info", "exclude"), "*.log\n.worktrees/\n");
        File.WriteAllText(Path.Combine(WorktreePath, "ignored.log"), "keep");
        var away = WorktreePath + "-away";
        Directory.Move(WorktreePath, away);
        await OpenAsync();
        _dialogs.Answer(new DeleteWorktreeDialogResult(Force: false, DeleteBranch: true), () => Directory.Move(away, WorktreePath));

        await _main.Worktree.DeleteAsync(_tab, Item());

        Assert.True(File.Exists(Path.Combine(WorktreePath, "ignored.log")));
        Assert.True(IsRegistered());
        Assert.StartsWith("Nothing was deleted. The folder of this worktree is back.", _tab.Progress.Error);
    });

    [Fact]
    public Task CancelAfterFileAppearsInUninitializedGitlink_KeepsEverything() => UiThread.Run(async () =>
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        _repo.Run("submodule", "--quiet", "add", child.RepoPath, "lib");
        _repo.Commit("Add submodule");
        AddWorktree();
        var file = Path.Combine(WorktreePath, "lib", "keep.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await OpenAsync();
        _dialogs.Answer(null, () => File.WriteAllText(file, "original bytes"));

        await _main.Worktree.DeleteAsync(_tab, Item());

        Assert.Equal("original bytes", File.ReadAllText(file));
        Assert.True(IsRegistered());
        Assert.NotEmpty(_repo.Run("branch", "--list", "feature").StandardOutput.Trim());
    });

    [Fact]
    public Task GitlinkRemovedFromIndexWhileQuestionIsOpen_ProtectsNewFile() => UiThread.Run(async () =>
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        _repo.Run("submodule", "--quiet", "add", child.RepoPath, "lib");
        _repo.Commit("Add submodule");
        AddWorktree();
        File.WriteAllText(Path.Combine(WorktreePath, "base.txt"), "already changed");
        var file = Path.Combine(WorktreePath, "lib", "keep.txt");
        byte[] bytes = [0, 1, 2, 255];
        await OpenAsync();
        _dialogs.Answer(new DeleteWorktreeDialogResult(Force: true, DeleteBranch: true), () =>
        {
            _repo.Run("-C", WorktreePath, "rm", "--cached", "-f", "--", "lib");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
        });

        await _main.Worktree.DeleteAsync(_tab, Item());

        Assert.True(Assert.IsType<DeleteWorktreeDialogRequest>(Assert.Single(_dialogs.Shown)).ChangesCount > 0);
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Contains("lib", _tab.Progress.Error);
        Assert.True(IsRegistered());
        Assert.NotEmpty(_repo.Run("branch", "--list", "feature").StandardOutput.Trim());
    });

    [Fact]
    public Task GitlinkReplacedByFileWhileQuestionIsOpen_ProtectsReplacement() => UiThread.Run(async () =>
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        _repo.Run("submodule", "--quiet", "add", child.RepoPath, "lib");
        _repo.Commit("Add submodule");
        AddWorktree();
        File.WriteAllText(Path.Combine(WorktreePath, "base.txt"), "already changed");
        var path = Path.Combine(WorktreePath, "lib");
        await OpenAsync();
        _dialogs.Answer(new DeleteWorktreeDialogResult(Force: true, DeleteBranch: true), () =>
        {
            _repo.Run("-C", WorktreePath, "rm", "--cached", "-f", "--", "lib");
            if (Directory.Exists(path))
            {
                TestFileSystem.DeleteDirectory(path, recursive: true);
            }
            File.WriteAllText(path, "replacement");
        });

        await _main.Worktree.DeleteAsync(_tab, Item());

        Assert.True(Assert.IsType<DeleteWorktreeDialogRequest>(Assert.Single(_dialogs.Shown)).ChangesCount > 0);
        Assert.Equal("replacement", File.ReadAllText(path));
        Assert.Contains("lib", _tab.Progress.Error);
        Assert.True(IsRegistered());
        Assert.NotEmpty(_repo.Run("branch", "--list", "feature").StandardOutput.Trim());
    });

    [Fact]
    public Task FileReplacingGitlink_UsesTheChangedFileConfirmation() => UiThread.Run(async () =>
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        _repo.Run("submodule", "--quiet", "add", child.RepoPath, "lib");
        _repo.Commit("Add submodule");
        AddWorktree();
        var path = Path.Combine(WorktreePath, "lib");
        Directory.Delete(path);
        File.WriteAllText(path, "replacement");
        await OpenAsync();
        _dialogs.Answer(null);

        await _main.Worktree.DeleteAsync(_tab, Item());

        var request = Assert.IsType<DeleteWorktreeDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.True(request.ChangesCount > 0);
        Assert.Equal("replacement", File.ReadAllText(path));
        Assert.True(IsRegistered());
    });

    [Fact]
    public Task AssumedUnchangedGitlinkReplacedByFile_ShowsChangedFileConfirmation() => UiThread.Run(async () =>
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        _repo.Run("submodule", "--quiet", "add", child.RepoPath, "lib");
        _repo.Commit("Add submodule");
        AddWorktree();
        _repo.Run("-C", WorktreePath, "update-index", "--assume-unchanged", "lib");
        var path = Path.Combine(WorktreePath, "lib");
        Directory.Delete(path);
        File.WriteAllText(path, "replacement");
        await OpenAsync();
        _dialogs.Answer(null);

        await _main.Worktree.DeleteAsync(_tab, Item());

        var request = Assert.IsType<DeleteWorktreeDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(1, request.ChangesCount);
        Assert.Equal("replacement", File.ReadAllText(path));
        Assert.True(IsRegistered());
        Assert.NotEmpty(_repo.Run("branch", "--list", "feature").StandardOutput.Trim());
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PruneThatLosesCommits_AsksAndKeepsThemAsABackup(bool confirm) => UiThread.Run(async () =>
    {
        var head = AddMissingDetachedWorktree();
        await OpenAsync();
        var statuses = RecordStatuses();
        _dialogs.Answer(confirm);

        await _main.Worktree.PruneAsync(_tab);

        var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
        Assert.True(request.Dangerous);
        Assert.Equal([$"{WorktreePath} ({head[..7]})"], request.Items);
        Assert.Equal(
            "1 missing worktree is on a detached HEAD, and no branch or tag has its last commits. Woodpile keeps them in Actions > Backups.",
            request.Detail);
        Assert.Equal(confirm ? head : string.Empty, BackupShas());
        Assert.Equal(!confirm, IsRegistered());
        Assert.Equal(confirm, statuses.Contains("Missing worktrees pruned. Their commits are in Actions > Backups as detached-feature."));
    });

    [Fact]
    public Task PruneThatLosesNothing_AsksNothing() => UiThread.Run(async () =>
    {
        AddWorktree();
        TestDirectory.Delete(WorktreePath);
        await OpenAsync();

        await _main.Worktree.PruneAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        Assert.False(IsRegistered());
        Assert.Empty(BackupShas());
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PruneThatLosesSubmoduleCommits_NamesTheSubmodule(bool missingBeforeTheQuestion) => UiThread.Run(async () =>
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        _repo.Run("submodule", "--quiet", "add", child.RepoPath, "lib");
        _repo.Commit("Add submodule");
        AddWorktree();
        _repo.Run("-C", WorktreePath, "submodule", "--quiet", "update", "--init");
        var submodule = Path.Combine(WorktreePath, "lib");
        CommitIn(submodule);
        var other = Path.Combine(_repo.RepoPath, ".worktrees", "other");
        _repo.Run("worktree", "add", "--quiet", "--detach", other);
        CommitIn(other);
        TestDirectory.Delete(other);
        await OpenAsync();
        if (missingBeforeTheQuestion)
        {
            TestDirectory.Delete(WorktreePath);
        }

        _dialogs.Answer(true, () => TestDirectory.Delete(WorktreePath));

        await _main.Worktree.PruneAsync(_tab);

        var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(missingBeforeTheQuestion, request.Items!.Contains($"{submodule} (1 commit)"));
        Assert.Equal(!missingBeforeTheQuestion, IsRegistered());
        Assert.Equal(!missingBeforeTheQuestion, _tab.Progress.Error?.StartsWith("Nothing was pruned. ", StringComparison.Ordinal) ?? false);
    });

    [Fact]
    public Task CancelledLabels_WriteNothing() => UiThread.Run(async () =>
    {
        AddWorktree();
        await OpenAsync();
        _dialogs.Answer(null);

        await _main.Worktree.EditLabelsAsync(_tab, Item());

        Assert.IsType<WorktreeLabelsDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_repo.RepoPath, ".git", "worktrees", "feature"), "woodpile.json"));
    });

    [Fact]
    public Task ConfirmedLabels_AreSaved() => UiThread.Run(async () =>
    {
        AddWorktree();
        await OpenAsync();
        var statuses = RecordStatuses();
        _dialogs.Answer(new WorktreeMetadata { Task = "A task" });

        await _main.Worktree.EditLabelsAsync(_tab, Item());

        Assert.Equal("A task", _repo.Run("config", "branch.feature.description").StandardOutput.Trim());
        Assert.Contains("Worktree labels updated: feature", statuses);
    });

    [Fact]
    public Task DiffAgainstBase_ShowsTheCommitsOfTheBranch() => UiThread.Run(async () =>
    {
        AddWorktree();
        File.WriteAllText(Path.Combine(WorktreePath, "feature.txt"), "feature");
        _repo.Run("-C", WorktreePath, "add", "feature.txt");
        _repo.Run("-C", WorktreePath, "commit", "--quiet", "-m", "Feature commit");
        await OpenAsync();
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Worktree.ShowDiffAgainstBaseAsync(_tab, Item());

        var request = Assert.IsType<DiffWindowDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(("Worktree branch diff", "main...feature · 1 file"), (request.Title, request.Header));
    });

    [Fact]
    public Task DiffAgainstBase_WithWhitespaceHidden_CountsTheHiddenFiles() => UiThread.Run(async () =>
    {
        _repo.WriteFile("spaces.txt", "one\n");
        _repo.Commit("Base");
        AddWorktree();
        File.WriteAllText(Path.Combine(WorktreePath, "spaces.txt"), "    one\n");
        _repo.Run("-C", WorktreePath, "add", "spaces.txt");
        _repo.Run("-C", WorktreePath, "commit", "--quiet", "-m", "Indent");
        await OpenAsync();
        _main.Diff.IgnoreWhitespaceChanges = true;
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Worktree.ShowDiffAgainstBaseAsync(_tab, Item());

        var request = Assert.IsType<DiffWindowDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal("main...feature · 1 file", request.Header);
        Assert.Equal("Only whitespace changes. They are hidden.", request.Diff.HiddenNotice);
    });

    // A tab loads its file list in the background and puts that in the status bar at any time.
    private ConcurrentQueue<string> RecordStatuses()
    {
        var statuses = new ConcurrentQueue<string>();
        _main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.StatusMessage))
            {
                statuses.Enqueue(_main.StatusMessage);
            }
        };
        return statuses;
    }

    private async Task OpenAsync()
    {
        _main = TestMainViewModel.Create(new SettingsStore(Path.Combine(_folder, "settings.json")), _ui, _dialogs);
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        // Becoming the active tab turns the watcher on again; these tests drive refreshes themselves.
        _tab.SetRefreshMode(RefreshMode.Paused);
    }

    private void BreakSubmodule(TempRepo child, bool initialized)
    {
        _repo.Run("submodule", "--quiet", "add", child.RepoPath, "lib");
        _repo.Commit("Add submodule");
        AddWorktree();
        var folder = Path.Combine(WorktreePath, "lib");
        if (initialized)
        {
            _repo.Run("-C", WorktreePath, "submodule", "--quiet", "update", "--init");
            File.Delete(Path.Combine(folder, "child.txt"));
            File.Delete(Path.Combine(folder, ".git"));
        }

        File.WriteAllText(Path.Combine(folder, ".git"), "gitdir: ../nowhere\n");
    }

    private void AddWorktree() => _repo.Run("worktree", "add", "--quiet", "-b", "feature", WorktreePath);

    private string AddMissingDetachedWorktree()
    {
        _repo.Run("worktree", "add", "--quiet", "--detach", WorktreePath);
        CommitIn(WorktreePath);
        var head = _repo.Run("-C", WorktreePath, "rev-parse", "HEAD").StandardOutput.Trim();
        TestDirectory.Delete(WorktreePath);
        return head;
    }

    private void CommitIn(string path) =>
        _repo.Run("-C", path, "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", "Only here");

    private bool IsRegistered() => Directory.Exists(Path.Combine(_repo.RepoPath, ".git", "worktrees", "feature"));

    private string BackupShas() =>
        _repo.Run("for-each-ref", "--format=%(objectname)", "refs/woodpile/backup/").StandardOutput.Trim();

    private WorktreeItem Item() => new(WorktreePath, isMain: false, "feature") { BranchName = "feature" };
}
