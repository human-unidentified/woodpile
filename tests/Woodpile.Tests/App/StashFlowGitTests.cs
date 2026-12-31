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
        _tab.Dispose();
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

        var request = Assert.IsType<DiffPreviewDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(("Stash diff", entry.Display), (request.Title, request.Header));
        Assert.Contains(request.Lines, line => line.Text.Contains("changed", StringComparison.Ordinal));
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

        var request = Assert.IsType<DiffPreviewDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Contains(request.Lines, LargeDiffState.IsLargeLine);
        Assert.Contains(await request.ShowAnyway!(), line => line.Kind == DiffLineKind.Added);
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
