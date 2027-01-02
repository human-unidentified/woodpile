using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class MergeFlowGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-merge-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public MergeFlowGitTests() =>
        SharedStart.CopyTo(_repo, nameof(MergeFlowGitTests), repo =>
        {
            repo.WriteFile("base.txt", "base");
            repo.Commit("Base commit");
        });

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public Task CancelledDialog_MergesNothing() => UiThread.Run(async () =>
    {
        AddFeatureBranch();
        await OpenAsync();
        var head = Head();
        _dialogs.Answer(null);

        await _main.Merge.ConfirmAndMergeAsync(_tab, "feature");

        Assert.Equal([new MergeDialogRequest("feature", "main")], _dialogs.Shown);
        Assert.Equal(head, Head());
        Assert.Equal(string.Empty, _tab.Progress.Title);
    });

    [Theory]
    [InlineData(MergeMode.Default, 1, true)]
    [InlineData(MergeMode.NoFastForward, 2, true)]
    [InlineData(MergeMode.Squash, 0, false)]
    public Task ConfirmedDialog_MergesInTheChosenMode(MergeMode mode, int parents, bool headMoves) => UiThread.Run(async () =>
    {
        AddFeatureBranch();
        await OpenAsync();
        var head = Head();
        _dialogs.Answer(new MergeDialogResult(mode));

        await _main.Merge.ConfirmAndMergeAsync(_tab, "feature", "abc (Feature commit)");

        Assert.Equal([new MergeDialogRequest("abc (Feature commit)", "main")], _dialogs.Shown);
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "feature.txt")));
        Assert.Equal(headMoves, head != Head());
        Assert.Equal(parents, _repo.Run("rev-list", "--parents", "-n", "1", "HEAD").StandardOutput.Trim().Split(' ').Length - 1);
    });

    [Fact]
    public Task Candidates_AreTheOtherBranches() => UiThread.Run(async () =>
    {
        AddFeatureBranch();
        await OpenAsync();

        var candidates = await _main.Merge.ReadCandidatesAsync(_tab);

        Assert.Equal([new MergeCandidate("feature", "feature")], candidates);
        Assert.Empty(_dialogs.Shown);
    });

    [Fact]
    public Task NoOtherBranch_ShowsTheError() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _dialogs.Answer(FakeDialogs.Close);

        Assert.Null(await _main.Merge.ReadCandidatesAsync(_tab));

        Assert.Equal([new ShownError("Merge", "No branches available to merge.")], _dialogs.Shown);
    });

    [Fact]
    public Task TabThatIsNotActiveAfterTheRead_OpensNoDialog() => UiThread.Run(async () =>
    {
        AddFeatureBranch();
        await OpenAsync();
        _main.ActiveTab = null;

        await Assert.ThrowsAsync<OperationCanceledException>(() => _main.Merge.ReadCandidatesAsync(_tab));
        await Assert.ThrowsAsync<OperationCanceledException>(() => _main.Merge.ConfirmAndMergeAsync(_tab, "feature"));

        Assert.Empty(_dialogs.Shown);
    });

    [Theory]
    [InlineData("feature", true)]
    [InlineData("unrelated", false)]
    [InlineData("missing", false)]
    public Task Dialog_GetsTheFilesThatWouldConflict(string source, bool conflicts) => UiThread.Run(async () =>
    {
        _repo.Run("switch", "--quiet", "-c", "feature");
        _repo.WriteFile("base.txt", "theirs");
        _repo.Commit("Theirs");
        _repo.Run("switch", "--quiet", "--orphan", "unrelated");
        _repo.WriteFile("base.txt", "other");
        _repo.Commit("Other root");
        _repo.Run("switch", "--quiet", "main");
        _repo.WriteFile("base.txt", "ours");
        _repo.Commit("Ours");
        await OpenAsync();
        _dialogs.Answer(null);

        await _main.Merge.ConfirmAndMergeAsync(_tab, source);

        var request = Assert.IsType<MergeDialogRequest>(Assert.Single(_dialogs.Shown));
        // The git of the test computer can be older than the trial merge.
        var known = conflicts && GitVersionRequirement.SupportsMergeTree(_tab.Session.Runner.Version);
        Assert.Equal(known ? ["base.txt"] : null, request.ConflictFiles);
    });

    private async Task OpenAsync()
    {
        _main = TestMainViewModel.Create(new SettingsStore(Path.Combine(_folder, "settings.json")), _ui, _dialogs);
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        // Becoming the active tab turns the watcher on again; these tests drive refreshes themselves.
        _tab.SetRefreshMode(RefreshMode.Paused);
    }

    private void AddFeatureBranch()
    {
        _repo.Run("switch", "--quiet", "-c", "feature");
        _repo.WriteFile("feature.txt", "feature");
        _repo.Commit("Feature commit");
        _repo.Run("switch", "--quiet", "main");
    }

    private string Head() => _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
}
