using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class HistoryAfterCommandGitTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyACommandThatChangesTheCommits_LoadsTheHistory(bool allBranches)
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First");
        var worktree = Path.Combine(repo.RepoPath, ".worktrees", "side");
        repo.Run("worktree", "add", "--quiet", "-b", "side", worktree);
        var loaded = await ReadTipsAsync();

        repo.Run("worktree", "lock", worktree);
        Assert.False(NeedsLoad(await ReadTipsAsync()));

        repo.WriteFile("file.txt", "two");
        repo.Run("stash", "--quiet");
        Assert.False(NeedsLoad(await ReadTipsAsync()));

        repo.Branch("same-commit");
        repo.Checkout("same-commit");
        Assert.False(NeedsLoad(await ReadTipsAsync()));

        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Second");
        Assert.True(NeedsLoad(await ReadTipsAsync()));

        bool NeedsLoad(HistoryTips? current) => HistoryAfterCommand.NeedsLoad(loaded, current, RepoChangeKind.None);

        async Task<HistoryTips?> ReadTipsAsync()
        {
            var parser = new RefParser(repo.Runner);
            var refs = await parser.ReadRefsAsync(repo.RepoPath);
            return HistoryTips.Create(allBranches, refs, (await parser.ReadHeadAsync(repo.RepoPath)).Sha, string.Empty);
        }
    }
}
