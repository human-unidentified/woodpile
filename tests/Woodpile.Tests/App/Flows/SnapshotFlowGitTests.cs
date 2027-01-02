using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class SnapshotFlowGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-snapshot-flow-").FullName;
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public async Task Save_MakesASnapshotAndComesBackToTheList()
    {
        await OpenAsync();
        _dialogs.Answer(new SnapshotsDialogResult(SnapshotActionKind.Save));
        _dialogs.Answer(new SnapshotsDialogResult(SnapshotActionKind.Save));
        _dialogs.Answer(null);

        await _main.SnapshotList.OpenAsync(_tab);

        var requests = _dialogs.Shown.Cast<SnapshotsDialogRequest>().ToList();
        Assert.Empty(requests[0].Snapshots);
        Assert.Null(requests[0].Notice);
        Assert.Equal(SnapshotKind.Manual, Assert.Single(requests[1].Snapshots).Kind);
        Assert.Equal("Saved a snapshot with 1 file.", requests[1].Notice);
        Assert.Single(requests[2].Snapshots);
        Assert.Equal("There is no new unsaved work to save.", requests[2].Notice);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Restore_AsksFirst(bool confirm)
    {
        await OpenAsync();
        var snapshot = await SaveAsync();
        _repo.WriteFile("a.txt", "newer\n");
        _dialogs.Answer(new SnapshotsDialogResult(SnapshotActionKind.Restore, snapshot));
        _dialogs.Answer(confirm);

        await _main.SnapshotList.OpenAsync(_tab);

        var question = Assert.IsType<ConfirmRequest>(_dialogs.Shown[1]);
        Assert.True(question.Dangerous);
        Assert.Equal(["a.txt"], question.Items);
        Assert.Equal(confirm ? "work\n" : "newer\n", File.ReadAllText(Path.Combine(_repo.RepoPath, "a.txt")));
        Assert.Equal(confirm ? 2 : 1, (await ListAsync()).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delete_AsksFirst(bool confirm)
    {
        await OpenAsync();
        var snapshot = await SaveAsync();
        _dialogs.Answer(new SnapshotsDialogResult(SnapshotActionKind.Delete, snapshot));
        _dialogs.Answer(confirm);
        _dialogs.Answer(null);

        await _main.SnapshotList.OpenAsync(_tab);

        Assert.True(Assert.IsType<ConfirmRequest>(_dialogs.Shown[1]).Dangerous);
        Assert.Equal(confirm ? 0 : 1, (await ListAsync()).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteOld_ShowsTheListFirst(bool confirm)
    {
        await OpenAsync(new Settings { Snapshots = new() { KeepCount = 1 } });
        await SaveAsync(SnapshotKind.Auto);
        _repo.WriteFile("a.txt", "newer\n");
        var newest = await SaveAsync(SnapshotKind.Auto);
        _dialogs.Answer(new SnapshotsDialogResult(SnapshotActionKind.DeleteOld));
        _dialogs.Answer(confirm);
        _dialogs.Answer(null);

        await _main.SnapshotList.OpenAsync(_tab);

        var question = Assert.IsType<ConfirmRequest>(_dialogs.Shown[1]);
        Assert.True(question.Dangerous);
        Assert.Single(question.Items!);
        var left = await ListAsync();
        Assert.Equal(confirm ? 1 : 2, left.Count);
        Assert.Equal(newest.Sha, left[0].Sha);
    }

    [Fact]
    public async Task Open_DuringAMerge_BlocksTheRestore()
    {
        await OpenAsync();
        File.WriteAllText(Path.Combine(_repo.RepoPath, ".git", "MERGE_HEAD"), _repo.Run("rev-parse", "HEAD").StandardOutput);
        _dialogs.Answer(null);

        await _main.SnapshotList.OpenAsync(_tab);

        var request = Assert.IsType<SnapshotsDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(RewriteOps.UnfinishedOperationMessage, request.RestoreBlockedReason);
    }

    private Task<IReadOnlyList<WorktreeSnapshot>> ListAsync() => new SnapshotOps(_repo.Runner).ListAsync(_repo.RepoPath);

    private async Task<WorktreeSnapshot> SaveAsync(SnapshotKind kind = SnapshotKind.Manual) =>
        (await new SnapshotOps(_repo.Runner).CreateAsync(_repo.RepoPath, Path.Combine(_repo.RepoPath, ".git"), kind, 1024)).Snapshot!;

    private async Task OpenAsync(Settings? settings = null)
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        _repo.WriteFile("a.txt", "work\n");
        var ui = new InlineUiDispatcher();
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        store.Save(settings ?? new Settings());
        _main = new MainWindowViewModel(
            store,
            fileLog: null,
            new FakeBin(),
            ui,
            _dialogs,
            cacheDirectory: Path.Combine(_folder, "cache"),
            toHexColor: ColorText.ToHex);
        _main.LoadPreferences();
        _tab = await TestTab.OpenAsync(_repo, ui);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
    }
}
