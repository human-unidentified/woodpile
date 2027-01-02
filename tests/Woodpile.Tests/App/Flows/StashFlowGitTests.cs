using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class StashFlowGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-stash-").FullName;
    private readonly SettingsStore _store;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public StashFlowGitTests()
    {
        _store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        SharedStart.CopyTo(_repo, nameof(StashFlowGitTests), repo =>
        {
            repo.WriteFile("a.txt", "first");
            repo.Commit("Add a file");
        });
    }

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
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

    private async Task<StashItem> CreateStashAsync(string message = "Saved work")
    {
        _repo.WriteFile("a.txt", "changed");
        _repo.Run("stash", "push", "-m", message);
        await _tab.RefreshRefsAsync();
        return Assert.Single(_tab.Stashes);
    }

    [Fact]
    public Task RestoreFile_ReplacesOneFileAfterTheQuestionAndKeepsTheStash() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _repo.WriteFile("b.txt", "new");
        _repo.WriteFile("a.txt", "changed");
        _repo.Run("stash", "push", "-u", "-m", "Saved work");
        // "stash push -u" does not remove the file with the literal pathspecs of GitRunner.
        File.Delete(Path.Combine(_repo.RepoPath, "b.txt"));
        await _tab.RefreshRefsAsync();
        var entry = Assert.Single(_tab.Stashes);
        var files = await new StashOps(_tab.Session.Runner).ReadFilesAsync(_tab.RepoPath, entry.Sha, TestContext.Current.CancellationToken);
        Assert.Equal(["a.txt", "b.txt"], files.Select(file => file.Path));
        _repo.WriteFile("a.txt", "local edit");
        _dialogs.Answer(files[0]);
        _dialogs.Answer(true);

        await _main.Stashes.RestoreFileAsync(_tab, entry);

        Assert.True(Assert.IsType<ConfirmRequest>(_dialogs.Shown[1]).Dangerous);
        Assert.Equal("changed", ReadFile("a.txt"));
        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, "b.txt")));
        Assert.Equal(string.Empty, _repo.Run("diff", "--cached", "--name-only").StandardOutput);
        Assert.Single(_repo.Run("stash", "list").StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        var backups = new RewriteOps(_tab.Session.Runner);
        var backup = Assert.Single(await backups.ListBackupsAsync(_tab.RepoPath, TestContext.Current.CancellationToken));
        await backups.RestoreDiscardBackupAsync(_tab.RepoPath, backup.RefName, TestContext.Current.CancellationToken);
        Assert.Equal("local edit", ReadFile("a.txt"));
    });

    [Fact]
    public Task RestoreFile_NewFileNeedsNoQuestion() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _repo.WriteFile("folder/b.txt", "new");
        _repo.Run("stash", "push", "-u");
        Directory.Delete(Path.Combine(_repo.RepoPath, "folder"), recursive: true);
        await _tab.RefreshRefsAsync();
        var entry = Assert.Single(_tab.Stashes);
        var file = Assert.Single(await new StashOps(_tab.Session.Runner).ReadFilesAsync(_tab.RepoPath, entry.Sha, TestContext.Current.CancellationToken));
        _dialogs.Answer(file);

        await _main.Stashes.RestoreFileAsync(_tab, entry);

        Assert.Single(_dialogs.Shown);
        Assert.Equal("new", ReadFile("folder/b.txt"));
        Assert.Equal("?? folder/", _repo.Run("status", "--porcelain").StandardOutput.Trim());
    });

    [Fact]
    public Task RestoreFile_RefusedReplaceChangesNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var entry = await CreateStashAsync();
        _repo.WriteFile("a.txt", "local edit");
        var file = Assert.Single(await new StashOps(_tab.Session.Runner).ReadFilesAsync(_tab.RepoPath, entry.Sha, TestContext.Current.CancellationToken));
        _dialogs.Answer(file);
        _dialogs.Answer(false);

        await _main.Stashes.RestoreFileAsync(_tab, entry);

        Assert.Equal("local edit", ReadFile("a.txt"));
        Assert.Empty(await new RewriteOps(_tab.Session.Runner).ListBackupsAsync(_tab.RepoPath, TestContext.Current.CancellationToken));
    });

    [Fact]
    public async Task RestoreFile_RefusesAFolderInTheWayADeletedFileAndAChangedList()
    {
        var ops = new StashOps(_repo.Runner);
        _repo.Run("rm", "-q", "a.txt");
        _repo.Run("stash", "push");
        var sha = _repo.Run("rev-parse", "stash@{0}").StandardOutput.Trim();
        var deleted = Assert.Single(await ops.ReadFilesAsync(_repo.RepoPath, sha, TestContext.Current.CancellationToken));
        Assert.Equal(FileChangeStatus.Deleted, deleted.Status);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ops.RestoreFileAsync(_repo.RepoPath, "stash@{0}", sha, deleted, replace: true, cancellationToken: TestContext.Current.CancellationToken));

        var present = deleted with { Status = FileChangeStatus.Modified };
        File.Delete(Path.Combine(_repo.RepoPath, "a.txt"));
        _repo.WriteFile("a.txt/inside.txt", "keep");
        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ops.RestoreFileAsync(_repo.RepoPath, "stash@{0}", sha, present, replace: true, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains("in the way", blocked.Message);
        Assert.Equal("keep", ReadFile("a.txt/inside.txt"));

        var stale = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ops.RestoreFileAsync(_repo.RepoPath, "stash@{0}", new string('1', 40), present, replace: true, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("Stash list changed. Refresh and try again.", stale.Message);
    }

    [Fact]
    public Task Create_Cancel_AddsNothingAndSavesNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _repo.WriteFile("a.txt", "changed");
        var settings = ReadSettings();
        _dialogs.Answer(null);

        await _main.Stashes.CreateAsync(_tab);

        Assert.IsType<StashDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal("changed", ReadFile("a.txt"));
        Assert.Equal(string.Empty, _repo.Run("stash", "list").StandardOutput.Trim());
        Assert.Equal(string.Empty, _tab.Progress.Title);
        Assert.Equal(settings, ReadSettings());
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Create_Confirm_StashesWithTheChosenOptions(bool includeUntracked) => UiThread.Run(async () =>
    {
        await OpenAsync();
        _repo.WriteFile("a.txt", "changed");
        _repo.WriteFile("new.txt", "new");
        _dialogs.Answer(new StashDialogResult("Work in progress", includeUntracked));

        await _main.Stashes.CreateAsync(_tab);

        Assert.IsType<StashDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal("first", ReadFile("a.txt"));
        Assert.Equal(!includeUntracked, File.Exists(Path.Combine(_repo.RepoPath, "new.txt")));
        Assert.Contains("Work in progress", _repo.Run("stash", "list").StandardOutput, StringComparison.Ordinal);
        Assert.False(_tab.Progress.IsVisible);
        Assert.Null(_tab.Progress.Error);
    });

    [Fact]
    public Task ShowDiff_ShowsTheStashAndChangesNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var entry = await CreateStashAsync();
        var settings = ReadSettings();
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Stashes.ShowDiffAsync(_tab, entry);

        var request = Assert.IsType<DiffWindowDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(("Stash diff", entry.Display), (request.Title, request.Header));
        Assert.Contains(request.Diff.Lines!, line => line.Text.Contains("changed", StringComparison.Ordinal));
        Assert.Contains("stash@{0}", _repo.Run("stash", "list").StandardOutput, StringComparison.Ordinal);
        Assert.Equal(settings, ReadSettings());
    });

    [Fact]
    public Task ShowDiff_OfALargeFile_OffersToReadAll() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _repo.WriteFile("a.txt", string.Concat(Enumerable.Repeat(new string('x', 1000) + "\n", 4500)));
        await _tab.CreateStashAsync("Large", includeUntracked: false, onOutput: null, CancellationToken.None);
        var entry = new StashItem(Assert.Single(await new StashOps(_tab.Session.Runner).ListAsync(_tab.RepoPath)));
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Stashes.ShowDiffAsync(_tab, entry);

        var diff = Assert.IsType<DiffWindowDialogRequest>(Assert.Single(_dialogs.Shown)).Diff;
        Assert.Contains(diff.Lines!, LargeDiffState.IsLargeLine);
        var reloads = 0;
        diff.ReloadRequested += () => reloads++;
        diff.LargeDiff.ShowAnywayCommand.Execute(null);
        await diff.LoadAsync();
        Assert.Equal(1, reloads);
        Assert.Contains(diff.Lines!, line => line.Kind == DiffLineKind.Added);
    });

    [Fact]
    public Task ShowDiff_FollowsTheWhitespaceOptions() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _repo.WriteFile("b.txt", "one\ntwo\n");
        _repo.Commit("Add b");
        _repo.WriteFile("a.txt", "changed");
        _repo.WriteFile("b.txt", "one\n    two\n");
        await _tab.CreateStashAsync("Spaces", includeUntracked: false, onOutput: null, CancellationToken.None);
        var entry = new StashItem(Assert.Single(await new StashOps(_tab.Session.Runner).ListAsync(_tab.RepoPath)));
        _main.Diff.IgnoreWhitespaceChanges = true;
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Stashes.ShowDiffAsync(_tab, entry);

        var diff = Assert.IsType<DiffWindowDialogRequest>(Assert.Single(_dialogs.Shown)).Diff;
        Assert.Equal("Some files have only whitespace changes. They are hidden.", diff.HiddenNotice);
        Assert.Contains(diff.Lines!, line => line is { Kind: DiffLineKind.FileHeader, Text: "b.txt" });
        Assert.DoesNotContain(diff.Lines!, line => line.Text == "    two");
    });

    [Fact]
    public Task ShowDiff_ReadsAgainWhenAWhitespaceOptionChanges() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _repo.WriteFile("a.txt", "one\ntwo\n");
        _repo.Commit("Lines");
        _repo.WriteFile("a.txt", "one\n    two\n");
        await _tab.CreateStashAsync("Spaces", includeUntracked: false, onOutput: null, CancellationToken.None);
        var entry = new StashItem(Assert.Single(await new StashOps(_tab.Session.Runner).ListAsync(_tab.RepoPath)));
        var reloads = 0;
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Stashes.ShowDiffAsync(_tab, entry);
        var diff = Assert.IsType<DiffWindowDialogRequest>(Assert.Single(_dialogs.Shown)).Diff;
        diff.ReloadRequested += () => reloads++;
        _main.Diff.IgnoreWhitespaceChanges = true;

        // The window is closed, so the diff no longer follows the options.
        Assert.Equal(0, reloads);

        using var open = new DiffPreviewViewModel(
            _main.Diff,
            _tab,
            (whitespace, maxFileBytes, token) => new StashOps(_tab.Session.Runner)
                .ReadDiffAsync(_tab.RepoPath, entry.Sha, maxFileBytes, whitespace, token),
            "No changes.");
        await open.LoadAsync();
        Assert.Equal("Only whitespace changes. They are hidden.", open.HiddenNotice);
        open.ReloadRequested += () => reloads++;

        _main.Diff.ShowHiddenChanges();
        await open.LoadAsync();

        Assert.Equal(1, reloads);
        Assert.Null(open.HiddenNotice);
        Assert.Contains(open.Lines!, line => line is { Kind: DiffLineKind.Added, Text: "    two" });
    });

    [Fact]
    public Task ShowDiff_WhenGitCannotReadTheStash_ShowsTheError() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var entry = new StashItem(new StashEntry(
            "stash@{0}",
            "Missing",
            DateTimeOffset.UnixEpoch,
            new string('0', 40)));
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Stashes.ShowDiffAsync(_tab, entry);

        var error = Assert.IsType<ShownError>(Assert.Single(_dialogs.Shown));
        Assert.Equal("Stash diff", error.Title);
        Assert.NotEmpty(error.Message);
    });

    [Fact]
    public Task Apply_RestoresTheChangesAndKeepsTheStash() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var entry = await CreateStashAsync();

        await _main.Stashes.ApplyAsync(_tab, entry);

        Assert.Equal("changed", ReadFile("a.txt"));
        Assert.Contains("Saved work", _repo.Run("stash", "list").StandardOutput, StringComparison.Ordinal);
        Assert.Equal("Apply", _tab.Progress.Title);
        Assert.Null(_tab.Progress.Error);
    });

    [Fact]
    public Task Pop_RestoresTheChangesAndRemovesTheStash() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var entry = await CreateStashAsync();

        await _main.Stashes.PopAsync(_tab, entry);

        Assert.Equal("changed", ReadFile("a.txt"));
        Assert.Equal(string.Empty, _repo.Run("stash", "list").StandardOutput.Trim());
        Assert.Equal("Pop", _tab.Progress.Title);
        Assert.Null(_tab.Progress.Error);
    });

    [Fact]
    public Task Drop_Cancel_KeepsTheStashAndSavesNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var entry = await CreateStashAsync();
        var settings = ReadSettings();
        _dialogs.Answer(false);

        await _main.Stashes.DropAsync(_tab, entry);

        Assert.Equal(
            new ConfirmRequest(
                "Drop stash",
                $"Drop {entry.RefName}: {entry.Message}?",
                "Woodpile keeps a backup. You can restore it in Actions > Backups…",
                "Drop stash",
                Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.Contains("Saved work", _repo.Run("stash", "list").StandardOutput, StringComparison.Ordinal);
        Assert.Equal(string.Empty, _tab.Progress.Title);
        Assert.Equal(settings, ReadSettings());
    });

    [Fact]
    public Task Drop_Confirm_RemovesTheStash() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var entry = await CreateStashAsync();
        _dialogs.Answer(true);

        await _main.Stashes.DropAsync(_tab, entry);

        Assert.Equal(string.Empty, _repo.Run("stash", "list").StandardOutput.Trim());
        Assert.Equal("Drop stash", _tab.Progress.Title);
        Assert.Null(_tab.Progress.Error);
    });

    private string ReadFile(string path) => File.ReadAllText(Path.Combine(_repo.RepoPath, path));

    private string ReadSettings() => File.ReadAllText(_store.SettingsPath);
}
