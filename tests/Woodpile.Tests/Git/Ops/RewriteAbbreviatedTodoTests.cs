using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RewriteAbbreviatedTodoTests
{
    [Fact]
    public async Task DropAsync_AbbreviateCommandsEnabled_DropsCommitAndKeepsLocalEdit()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        repo.Run("config", "rebase.abbreviateCommands", "true");
        var target = Head(repo);
        repo.WriteFile("untracked-edit.txt", "edit\n");
        repo.Run("add", "untracked-edit.txt");

        var result = await new RewriteOps(repo.Runner).DropAsync(repo.RepoPath, target, AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.HasConflicts);
        Assert.Equal(["First", "Second", "Third"], Subjects(repo));
        Assert.Equal("edit\n", ReadText(repo, "untracked-edit.txt"));
    }

    [Fact]
    public async Task RewordAsync_AbbreviateCommandsEnabled_ChangesMessage()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        repo.Run("config", "rebase.abbreviateCommands", "true");
        var target = repo.Run("rev-parse", "HEAD~2").StandardOutput.Trim();

        var result = await new RewriteOps(repo.Runner).RewordAsync(repo.RepoPath, target, "Second rewritten\n", AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.HasConflicts);
        Assert.Equal(["First", "Second rewritten", "Third", "Fourth"], Subjects(repo));
    }
}
