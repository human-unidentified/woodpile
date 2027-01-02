using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.ViewModels.Flows;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class LostFoundFlowGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-lost-found-flow-").FullName;
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoreCommit_MakesOnlyABranch_AfterTheDialog(bool confirm)
    {
        await OpenAsync();
        var lost = Assert.Single((await ReadAsync()).Commits);
        var head = Output("rev-parse", "HEAD");
        var branch = Output("symbolic-ref", "HEAD");
        _dialogs.Answer(new LostFoundDialogResult(Lost: lost));
        _dialogs.Answer(confirm ? $"recovered/{lost.ShortSha}" : null);

        await _main.LostFound.OpenAsync(_tab);

        var question = Assert.IsType<RestoreBranchDialogRequest>(_dialogs.Shown[1]);
        Assert.Equal($"recovered/{lost.ShortSha}", question.Name);
        Assert.Equal(confirm ? lost.Sha : string.Empty, Output("for-each-ref", "--format=%(objectname)", "refs/heads/recovered"));
        Assert.Equal(head, Output("rev-parse", "HEAD"));
        Assert.Equal(branch, Output("symbolic-ref", "HEAD"));
        Assert.Empty(Output("status", "--porcelain"));
    }

    [Fact]
    public async Task RestoreCommit_WhenTheBranchAppeared_KeepsThatBranch()
    {
        await OpenAsync();
        var lost = Assert.Single((await ReadAsync()).Commits);
        _repo.Run("branch", "taken");
        _dialogs.Answer(new LostFoundDialogResult(Lost: lost));
        _dialogs.Answer("taken");

        await _main.LostFound.OpenAsync(_tab);

        Assert.Equal(Output("rev-parse", "HEAD"), Output("rev-parse", "refs/heads/taken"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoreStash_AsksFirst(bool confirm)
    {
        await OpenAsync();
        _repo.WriteFile("a.txt", "stashed\n");
        _repo.Run("stash", "push", "-m", "my work");
        _repo.Run("stash", "drop");
        var lost = Assert.Single((await ReadAsync()).Stashes);
        _dialogs.Answer(new LostFoundDialogResult(Lost: lost));
        _dialogs.Answer(confirm);

        await _main.LostFound.OpenAsync(_tab);

        Assert.True(Assert.IsType<ConfirmRequest>(_dialogs.Shown[1]).Dangerous);
        Assert.Equal(confirm ? lost.Sha : string.Empty, Output("stash", "list", "--format=%H"));
        Assert.Empty(Output("status", "--porcelain"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteBackupAndSnapshot_AskFirst(bool confirm)
    {
        await OpenAsync();
        _repo.Run("update-ref", "refs/woodpile/backup/20270102-030405", "HEAD");
        _repo.WriteFile("a.txt", "unsaved\n");
        await new SnapshotOps(_repo.Runner).CreateAsync(
            _repo.RepoPath,
            Path.Combine(_repo.RepoPath, ".git"),
            SnapshotKind.Manual,
            1024,
            cancellationToken: TestContext.Current.CancellationToken);
        _dialogs.Answer(null);
        await _main.LostFound.OpenAsync(_tab);
        var request = Assert.IsType<LostFoundDialogRequest>(Assert.Single(_dialogs.Shown));
        var backup = Assert.Single(request.Backups!);
        var snapshot = Assert.Single(request.Snapshots!);

        _dialogs.Answer(new LostFoundDialogResult(Backup: new RewriteBackupsDialogResult(RewriteBackupActionKind.Delete, [backup])));
        _dialogs.Answer(confirm);
        await _main.LostFound.OpenAsync(_tab);
        _dialogs.Answer(new LostFoundDialogResult(Snapshot: new SnapshotsDialogResult(SnapshotActionKind.Delete, snapshot)));
        _dialogs.Answer(confirm);
        await _main.LostFound.OpenAsync(_tab);

        Assert.Equal(confirm, Output("for-each-ref", "refs/woodpile").Length == 0);
        Assert.Equal("unsaved\n", File.ReadAllText(Path.Combine(_repo.RepoPath, "a.txt")));
    }

    [Fact]
    public async Task ReadLost_Cancelled_Stops()
    {
        await OpenAsync();
        _dialogs.Answer(null);
        await _main.LostFound.OpenAsync(_tab);
        var request = Assert.IsType<LostFoundDialogRequest>(Assert.Single(_dialogs.Shown));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.ReadLostAsync(new CancellationToken(canceled: true)));
    }

    [Theory]
    [InlineData("recovered/abc", "main")]
    [InlineData("recovered/abc-3", "Recovered/ABC", "recovered/abc-2")]
    [InlineData("recovered-abc", "recovered")]
    public void UniqueBranchName_AvoidsTheExistingNames(string expected, params string[] existing) =>
        Assert.Equal(expected, LostFoundFlow.UniqueBranchName("abc", existing));

    private Task<LostFoundList> ReadAsync() => new LostFoundOps(_repo.Runner).ReadAsync(_repo.RepoPath);

    private string Output(params string[] arguments) => _repo.Run(arguments).StandardOutput.Trim();

    private async Task OpenAsync()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        _repo.WriteFile("a.txt", "work\n");
        _repo.Commit("Lost");
        _repo.Run("reset", "--hard", "HEAD~1");
        var ui = new InlineUiDispatcher();
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        store.Save(new Settings());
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
