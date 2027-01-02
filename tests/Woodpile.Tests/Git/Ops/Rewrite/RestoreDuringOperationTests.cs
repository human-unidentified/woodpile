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
        await Assert.ThrowsAsync<GitException>(() => repo.Runner.RunAsync(repo.RepoPath, [command, "other"], cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(expected, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));
        // Made during the operation, so the branch check of the restore does not stop it first.
        var backup = await operations.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        repo.WriteFile("new.txt", "untracked text\n");
        var before = Snapshot(repo);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(RewriteOps.UnfinishedOperationMessage, exception.Message);
        Assert.Equal(before, Snapshot(repo));
    }

    [Theory]
    [InlineData("cherry-pick", RepoState.CherryPicking)]
    [InlineData("revert", RepoState.Reverting)]
    [InlineData("am", RepoState.ApplyingPatches)]
    public async Task ReadRestoreBlockedReasonAsync_UnfinishedOperation_IsBlocked(string command, RepoState expected)
    {
        using var repo = new TempRepo();
        CreateConflictingBranches(repo);
        if (command == "am")
        {
            var patch = Path.Combine(repo.RepoPath, ".git", "other.patch");
            File.WriteAllText(patch, repo.Run("format-patch", "-1", "--stdout", "other").StandardOutput);
            await Assert.ThrowsAsync<GitException>(() => repo.Runner.RunAsync(repo.RepoPath, ["am", patch], cancellationToken: TestContext.Current.CancellationToken));
        }
        else
        {
            // A revert of "Base" conflicts, because "Main" changed its line.
            var commit = command == "revert" ? "HEAD~1" : "other";
            await Assert.ThrowsAsync<GitException>(() => repo.Runner.RunAsync(repo.RepoPath, [command, commit], cancellationToken: TestContext.Current.CancellationToken));
        }

        Assert.Equal(expected, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(
            RewriteOps.UnfinishedOperationMessage,
            await new RewriteOps(repo.Runner).ReadRestoreBlockedReasonAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadRestoreBlockedReasonAsync_SequenceAfterManualCommit_IsBlocked(bool linkedWorktree)
    {
        using var repo = new TempRepo();
        CreateConflictingBranches(repo);
        repo.Checkout("other");
        repo.WriteFile("second.txt", "second\n");
        repo.Commit("Second");
        repo.Checkout("main");
        var path = repo.RepoPath;
        if (linkedWorktree)
        {
            path = Path.Combine(repo.RepoPath, ".worktrees", "linked");
            repo.Run("worktree", "add", "--quiet", "-b", "linked", path, "main");
        }

        await Assert.ThrowsAsync<GitException>(() => repo.Runner.RunAsync(path, ["cherry-pick", "other~1", "other"], cancellationToken: TestContext.Current.CancellationToken));
        File.WriteAllText(Path.Combine(path, "file.txt"), "resolved\n");
        await repo.Runner.RunAsync(path, ["commit", "--quiet", "-am", "resolved"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(RepoState.Clean, await new StatusParser(repo.Runner).ReadStateAsync(path, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(
            RewriteOps.UnfinishedOperationMessage,
            await new RewriteOps(repo.Runner).ReadRestoreBlockedReasonAsync(path, TestContext.Current.CancellationToken));
    }

    private static void CreateConflictingBranches(TempRepo repo) =>
        SharedStart.CopyTo(repo, nameof(RestoreDuringOperationTests), start =>
        {
            start.WriteFile("file.txt", "base\n");
            start.Commit("Base");
            start.Branch("other");
            start.WriteFile("file.txt", "main\n");
            start.Commit("Main");
            start.Checkout("other");
            start.WriteFile("file.txt", "other\n");
            start.Commit("Other");
            start.Checkout("main");
        });

    private static string Snapshot(TempRepo repo) => string.Join(
        "\n---\n",
        repo.Run("rev-parse", "HEAD").StandardOutput,
        repo.Run("ls-files", "--stage").StandardOutput,
        repo.Run("stash", "list").StandardOutput,
        repo.Run("for-each-ref", "refs/woodpile").StandardOutput,
        File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")),
        File.ReadAllText(Path.Combine(repo.RepoPath, "new.txt")));
}
