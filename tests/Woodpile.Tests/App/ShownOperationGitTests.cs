using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class ShownOperationGitTests : IDisposable
{
    private readonly TempRepo _repo = ConflictRepo.Create();
    private readonly InlineUiDispatcher _ui = new();
    private RepoTabViewModel _tab = null!;

    public void Dispose()
    {
        _tab.Dispose();
        _repo.Dispose();
    }

    private async Task OpenAsync() => _tab = await TestTab.OpenAsync(_repo, _ui);

    [Fact]
    public Task Skip_OfAnotherCherryPick_RunsNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();

        var shown = await StartAsync("cherry-pick", "one~1");
        _repo.Run("cherry-pick", "--abort");
        ConflictRepo.RunConflict(_repo, "cherry-pick", "two~1");

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.SkipOperationAsync(shown));

        Assert.Equal(Sha("two~1"), Sha("CHERRY_PICK_HEAD"));
    });

    [Fact]
    public Task Skip_AfterTheRebaseMovedToTheNextCommit_RunsNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();

        var shown = await StartAsync("rebase", "one");
        ConflictRepo.RunConflict(_repo, "rebase", "--skip");
        var next = Sha("REBASE_HEAD");

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.SkipOperationAsync(shown));

        Assert.Equal(next, Sha("REBASE_HEAD"));
    });

    [Fact]
    public Task Continue_OfAnotherMerge_RunsNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();

        var shown = await StartAsync("merge", "one");
        _repo.Run("merge", "--abort");
        ConflictRepo.RunConflict(_repo, "merge", "two");
        _repo.Run("add", "-A");

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.ContinueOperationAsync(shown));

        Assert.Equal(Sha("two"), Sha("MERGE_HEAD"));
    });

    [Fact]
    public Task Abort_OfAnotherSquashMerge_RunsNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();

        var shown = await StartAsync("merge", "--squash", "one");
        Assert.Equal(RepoState.Clean, shown.State);
        _repo.Run("reset", "--hard", "--quiet");
        ConflictRepo.RunConflict(_repo, "merge", "--squash", "two");

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.AbortOperationAsync(shown));

        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged").StandardOutput);
    });

    [Fact]
    public Task Continue_AfterACommitInTheSameRebaseStep_Continues() => UiThread.Run(async () =>
    {
        await OpenAsync();

        var shown = await StartAsync("rebase", "one");
        _repo.WriteFile("a.txt", "resolved");
        _repo.Commit("Resolve in a terminal");

        await _tab.ContinueOperationAsync(shown);

        Assert.Equal("2", (await File.ReadAllTextAsync(Path.Combine(_repo.RepoPath, ".git", "rebase-merge", "msgnum"))).Trim());
    });

    private async Task<OperationIdentity> StartAsync(params string[] arguments)
    {
        ConflictRepo.RunConflict(_repo, arguments);
        await _tab.RefreshStatusAsync();
        return _tab.ShownOperation;
    }

    private string Sha(string revision) => _repo.Run("rev-parse", revision).StandardOutput.Trim();
}
