using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class ConflictFlowGitTests : IAsyncLifetime
{
    private readonly TempRepo _repo = ConflictRepo.Create();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-conflicts-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private SettingsStore _store = null!;
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public async ValueTask InitializeAsync()
    {
        _store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        _main = TestMainViewModel.Create(_store, _ui, _dialogs);
        _main.PersistPreferences();
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        // Becoming the active tab turns the watcher on again; these tests drive refreshes themselves.
        _tab.SetRefreshMode(RefreshMode.Paused);
    }

    public ValueTask DisposeAsync()
    {
        _tab.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task UseOurs_CancelKeepsTheConflict_ConfirmTakesOurVersion()
    {
        var item = await StartConflictAsync("a.txt", "merge", "one");
        var settings = ReadSettings();

        _dialogs.Answer(false);
        await _main.Conflicts.UseOursAsync(_tab, item);

        Assert.Equal(
            new ConfirmRequest(
                "Resolve conflict",
                "Replace the file with our version?",
                "Your edits in \"a.txt\" are lost.",
                "Use ours",
                Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.Equal(settings, ReadSettings());
        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
        Assert.Contains("<<<<<<<", ReadFile("a.txt"), StringComparison.Ordinal);
        Assert.Equal(string.Empty, _tab.Progress.Title);

        _dialogs.Shown.Clear();
        _dialogs.Answer(true);
        await _main.Conflicts.UseOursAsync(_tab, item);

        Assert.Equal("main", ReadFile("a.txt"));
        Assert.Empty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
        Assert.False(_tab.Progress.IsVisible);
        Assert.Equal(0, _dialogs.UnusedAnswers);
    }

    [Fact]
    public async Task UseTheirs_CancelKeepsTheConflict_ConfirmTakesTheirVersion()
    {
        var item = await StartConflictAsync("a.txt", "merge", "one");
        var settings = ReadSettings();

        _dialogs.Answer(false);
        await _main.Conflicts.UseTheirsAsync(_tab, item);

        Assert.Equal(
            new ConfirmRequest(
                "Resolve conflict",
                "Replace the file with their version?",
                "Your edits in \"a.txt\" are lost.",
                "Use theirs",
                Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.Equal(settings, ReadSettings());
        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);

        _dialogs.Shown.Clear();
        _dialogs.Answer(true);
        await _main.Conflicts.UseTheirsAsync(_tab, item);

        Assert.Equal("one", ReadFile("a.txt"));
        Assert.Empty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task UseTheirs_WhenTheirSideDeletedTheFile_AsksToDeleteIt()
    {
        _repo.Run("checkout", "--quiet", "-b", "deleted", "HEAD~1");
        _repo.Run("rm", "--quiet", "b.txt");
        _repo.Run("commit", "--quiet", "-m", "Delete b");
        _repo.Checkout("main");
        var item = await StartConflictAsync("b.txt", "merge", "deleted");

        _dialogs.Answer(false);
        await _main.Conflicts.UseTheirsAsync(_tab, item);

        Assert.Equal(
            new ConfirmRequest(
                "Resolve conflict",
                "Delete the file? Their side deleted it.",
                "Your edits in \"b.txt\" are lost.",
                "Delete file",
                Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "b.txt")));

        _dialogs.Shown.Clear();
        _dialogs.Answer(true);
        await _main.Conflicts.UseTheirsAsync(_tab, item);

        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, "b.txt")));
        Assert.Empty(_repo.Run("ls-files", "--unmerged", "--", "b.txt").StandardOutput);
    }

    [Fact]
    public async Task MarkResolved_WithNoConflictMarkers_MarksItWithoutAQuestion()
    {
        var item = await StartConflictAsync("a.txt", "merge", "one");
        _repo.WriteFile("a.txt", "resolved");

        await _main.Conflicts.MarkResolvedAsync(_tab, item);

        Assert.Empty(_dialogs.Shown);
        Assert.Empty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
        Assert.Contains("a.txt", _repo.Run("diff", "--cached", "--name-only").StandardOutput);
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task MarkResolved_WithConflictMarkers_CancelKeepsConflict_ConfirmMarksIt()
    {
        var item = await StartConflictAsync("a.txt", "merge", "one");
        var settings = ReadSettings();
        var markers = ReadFile("a.txt");

        _dialogs.Answer(false);
        await _main.Conflicts.MarkResolvedAsync(_tab, item);

        Assert.Equal(
            new ConfirmRequest(
                "Resolve conflict",
                "\"a.txt\" still contains conflict markers. Mark it resolved anyway?",
                null,
                "Resolve anyway",
                Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.Equal(settings, ReadSettings());
        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
        Assert.Equal(markers, ReadFile("a.txt"));

        _dialogs.Shown.Clear();
        _dialogs.Answer(true);
        await _main.Conflicts.MarkResolvedAsync(_tab, item);

        Assert.Empty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
        Assert.Equal(markers, ReadFile("a.txt"));
        Assert.Contains("a.txt", _repo.Run("diff", "--cached", "--name-only").StandardOutput);
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task UndoResolved_PutsTheFileBackIntoConflict()
    {
        var item = await StartConflictAsync("a.txt", "merge", "one");
        _repo.WriteFile("a.txt", "resolved");
        await _main.Conflicts.MarkResolvedAsync(_tab, item);
        Assert.Empty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);

        await _main.Conflicts.UndoResolvedAsync(_tab, item);

        Assert.Empty(_dialogs.Shown);
        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
        Assert.Equal("resolved", ReadFile("a.txt"));
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task Abort_CancelKeepsTheMerge_ConfirmAbortsIt()
    {
        await StartConflictAsync("a.txt", "merge", "one");
        var settings = ReadSettings();

        _dialogs.Answer(false);
        await _main.Conflicts.AbortAsync(_tab);

        Assert.Equal(
            new ConfirmRequest(
                "Abort merge",
                "Abort the merge?",
                "All edits in the conflicted files and all staged changes are lost.",
                "Abort merge",
                Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.Equal(settings, ReadSettings());
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, ".git", "MERGE_HEAD")));
        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
        Assert.Equal(string.Empty, _tab.Progress.Title);

        _dialogs.Shown.Clear();
        _dialogs.Answer(true);
        await _main.Conflicts.AbortAsync(_tab);

        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, ".git", "MERGE_HEAD")));
        Assert.Empty(_repo.Run("status", "--porcelain").StandardOutput);
        Assert.Equal("main", ReadFile("a.txt"));
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task Abort_TakesTheDialogQueueOfTheTab()
    {
        await StartConflictAsync("a.txt", "merge", "one");
        var opened = false;
        _dialogs.AnswerAsync(false, async () =>
        {
            await _main.Conflicts.AbortAsync(_tab);
            await _tab.DialogCommands.RunAsync(() =>
            {
                opened = true;
                return Task.CompletedTask;
            });
        });

        await _main.Conflicts.AbortAsync(_tab);

        Assert.False(opened);
        Assert.Single(_dialogs.Shown);
    }

    [Theory]
    [InlineData("ours")]
    [InlineData("theirs")]
    [InlineData("resolved")]
    public async Task Resolve_TakesTheDialogQueueOfTheTab(string action)
    {
        var item = await StartConflictAsync("a.txt", "merge", "one");
        var read = new TaskCompletionSource();
        var reading = _tab.DialogCommands.RunAsync(() => read.Task);

        await (action switch
        {
            "ours" => _main.Conflicts.UseOursAsync(_tab, item),
            "theirs" => _main.Conflicts.UseTheirsAsync(_tab, item),
            _ => _main.Conflicts.MarkResolvedAsync(_tab, item),
        });

        Assert.Empty(_dialogs.Shown);
        read.SetResult();
        await reading;
    }

    [Fact]
    public async Task Skip_TakesTheDialogQueueOfTheTab()
    {
        await StartConflictAsync("b.txt", "cherry-pick", "one");
        var read = new TaskCompletionSource();
        var reading = _tab.DialogCommands.RunAsync(() => read.Task);

        await _main.Conflicts.SkipAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        read.SetResult();
        await reading;
    }

    [Fact]
    public async Task Abort_Rebase_WarnsThatTrackedChangesAreLost()
    {
        await StartConflictAsync("a.txt", "rebase", "one");

        _dialogs.Answer(false);
        await _main.Conflicts.AbortAsync(_tab);

        Assert.Equal(
            new ConfirmRequest(
                "Abort rebase",
                "Abort the rebase?",
                "Resolved conflicts and all uncommitted changes in tracked files are lost.",
                "Abort rebase",
                Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.True(Directory.Exists(Path.Combine(_repo.RepoPath, ".git", "rebase-merge")));
    }

    [Fact]
    public async Task Skip_CherryPick_CancelKeepsIt_ConfirmDropsIt()
    {
        await StartConflictAsync("b.txt", "cherry-pick", "one");
        var settings = ReadSettings();

        _dialogs.Answer(false);
        await _main.Conflicts.SkipAsync(_tab);

        Assert.Equal(
            new ConfirmRequest(
                "Skip cherry-pick",
                "Skip this cherry-pick?",
                "The cherry-pick is dropped. All edits in the conflicted files and all staged changes are lost.",
                "Skip cherry-pick",
                Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.Equal(settings, ReadSettings());
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, ".git", "CHERRY_PICK_HEAD")));
        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged", "--", "b.txt").StandardOutput);
        Assert.Equal(string.Empty, _tab.Progress.Title);

        _dialogs.Shown.Clear();
        _dialogs.Answer(true);
        await _main.Conflicts.SkipAsync(_tab);

        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, ".git", "CHERRY_PICK_HEAD")));
        Assert.Empty(_repo.Run("status", "--porcelain").StandardOutput);
        Assert.Equal("main", ReadFile("b.txt"));
        Assert.False(_tab.Progress.IsVisible);
    }

    [Fact]
    public async Task Skip_Rebase_NamesTheCommitAndSaysResolvedConflictsAreLost()
    {
        await StartConflictAsync("a.txt", "rebase", "one");

        _dialogs.Answer(false);
        await _main.Conflicts.SkipAsync(_tab);

        Assert.Equal(
            new ConfirmRequest(
                "Skip commit",
                "Skip this commit?",
                "The commit is dropped. Resolved conflicts and all uncommitted changes in tracked files are lost.",
                "Skip commit",
                Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.True(Directory.Exists(Path.Combine(_repo.RepoPath, ".git", "rebase-merge")));
        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
    }

    [Fact]
    public async Task Continue_Merge_FinishesWithoutAQuestion()
    {
        await StartConflictAsync("a.txt", "merge", "one");
        _repo.WriteFile("a.txt", "resolved a");
        _repo.WriteFile("b.txt", "resolved b");
        _repo.Run("add", "-A");
        await _tab.RefreshStatusAsync(TestContext.Current.CancellationToken);

        await _main.Conflicts.ContinueAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, ".git", "MERGE_HEAD")));
        Assert.Equal("resolved a", ReadFile("a.txt"));
        Assert.Equal("resolved b", ReadFile("b.txt"));
        Assert.Equal(2, _repo.Run("rev-list", "--parents", "-n", "1", "HEAD").StandardOutput.Trim().Split(' ').Length - 1);
        Assert.False(_tab.Progress.IsVisible);
    }

    private async Task<ConflictFileItem> StartConflictAsync(string path, params string[] arguments)
    {
        ConflictRepo.RunConflict(_repo, arguments);
        await _tab.RefreshStatusAsync();
        return _tab.ConflictFiles.Single(file => file.Path == path);
    }

    private string ReadFile(string path) => File.ReadAllText(Path.Combine(_repo.RepoPath, path));

    private string ReadSettings() => File.ReadAllText(_store.SettingsPath);
}
