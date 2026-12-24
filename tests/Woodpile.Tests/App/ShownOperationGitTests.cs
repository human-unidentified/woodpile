using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class ShownOperationGitTests : IAsyncLifetime
{
    private readonly TempRepo _repo = ConflictRepo.Create();
    private RepoTabViewModel _tab = null!;

    public async Task InitializeAsync() => _tab = await TestTab.OpenAsync(_repo, new InlineUiDispatcher());

    public Task DisposeAsync()
    {
        _tab.Dispose();
        _repo.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Skip_OfAnotherCherryPick_RunsNothing()
    {
        var shown = await StartAsync("cherry-pick", "one~1");
        _repo.Run("cherry-pick", "--abort");
        ConflictRepo.RunConflict(_repo, "cherry-pick", "two~1");

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.SkipOperationAsync(shown));

        Assert.Equal(Sha("two~1"), Sha("CHERRY_PICK_HEAD"));
    }

    [Fact]
    public async Task Skip_AfterTheRebaseMovedToTheNextCommit_RunsNothing()
    {
        var shown = await StartAsync("rebase", "one");
        ConflictRepo.RunConflict(_repo, "rebase", "--skip");
        var next = Sha("REBASE_HEAD");

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.SkipOperationAsync(shown));

        Assert.Equal(next, Sha("REBASE_HEAD"));
    }

    [Fact]
    public async Task Continue_OfAnotherMerge_RunsNothing()
    {
        var shown = await StartAsync("merge", "one");
        _repo.Run("merge", "--abort");
        ConflictRepo.RunConflict(_repo, "merge", "two");
        _repo.Run("add", "-A");

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.ContinueOperationAsync(shown));

        Assert.Equal(Sha("two"), Sha("MERGE_HEAD"));
    }

    [Fact]
    public async Task Abort_OfAnotherSquashMerge_RunsNothing()
    {
        var shown = await StartAsync("merge", "--squash", "one");
        Assert.Equal(RepoState.Clean, shown.State);
        _repo.Run("reset", "--hard", "--quiet");
        ConflictRepo.RunConflict(_repo, "merge", "--squash", "two");

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.AbortOperationAsync(shown));

        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged").StandardOutput);
    }

    [Fact]
    public async Task Continue_AfterACommitInTheSameRebaseStep_Continues()
    {
        var shown = await StartAsync("rebase", "one");
        _repo.WriteFile("a.txt", "resolved");
        _repo.Commit("Resolve in a terminal");

        await _tab.ContinueOperationAsync(shown);

        Assert.Equal("2", (await File.ReadAllTextAsync(Path.Combine(_repo.RepoPath, ".git", "rebase-merge", "msgnum"))).Trim());
    }

    private async Task<OperationIdentity> StartAsync(params string[] arguments)
    {
        ConflictRepo.RunConflict(_repo, arguments);
        await _tab.ShowCurrentStatusAsync();
        return _tab.ShownOperation;
    }

    private string Sha(string revision) => _repo.Run("rev-parse", revision).StandardOutput.Trim();
}
