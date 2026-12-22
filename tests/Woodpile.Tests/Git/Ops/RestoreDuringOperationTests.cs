using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RestoreDuringOperationTests
{
    [Theory]
    [InlineData("rebase", RepoState.Rebasing, true)]
    [InlineData("rebase", RepoState.Rebasing, false)]
    [InlineData("merge", RepoState.Merging, true)]
    [InlineData("merge", RepoState.Merging, false)]
    public async Task UndoBackupAsync_UnfinishedOperation_ThrowsAndChangesNothing(
        string command,
        RepoState expected,
        bool stashLocalChanges)
    {
        using var repo = new TempRepo();
        var operations = new RewriteOps(repo.Runner);
        CreateConflictingBranches(repo);
        await Assert.ThrowsAsync<GitException>(() => repo.Runner.RunAsync(repo.RepoPath, [command, "other"]));
        Assert.Equal(expected, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath));
        // Made during the operation, so the branch check of the restore does not stop it first.
        var backup = await operations.CreateBackupAsync(repo.RepoPath);
        repo.WriteFile("new.txt", "untracked text\n");
        var before = Snapshot(repo);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges));

        Assert.Equal(RewriteOps.UnfinishedOperationMessage, exception.Message);
        Assert.Equal(before, Snapshot(repo));
    }

    private static void CreateConflictingBranches(TempRepo repo)
    {
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("Base");
        repo.Branch("other");
        repo.WriteFile("file.txt", "main\n");
        repo.Commit("Main");
        repo.Checkout("other");
        repo.WriteFile("file.txt", "other\n");
        repo.Commit("Other");
        repo.Checkout("main");
    }

    private static string Snapshot(TempRepo repo) => string.Join(
        "\n---\n",
        repo.Run("rev-parse", "HEAD").StandardOutput,
        repo.Run("ls-files", "--stage").StandardOutput,
        repo.Run("stash", "list").StandardOutput,
        repo.Run("for-each-ref", "refs/woodpile").StandardOutput,
        File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")),
        File.ReadAllText(Path.Combine(repo.RepoPath, "new.txt")));
}
