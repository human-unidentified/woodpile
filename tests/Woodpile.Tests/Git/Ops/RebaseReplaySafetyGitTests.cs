using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RebaseReplaySafetyGitTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task AutostashRename_ProtectsPendingAddition(bool skip, bool collision)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "addition");
        repo.WriteFile("old/target.local", "incoming\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Add target");
        var addition = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.Run("switch", "-c", "feature");
        repo.WriteFile("conflict.txt", "feature\n");
        repo.Commit("Conflict");
        repo.WriteFile("later.txt", "later\n");
        repo.Commit("Later");
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("switch", "feature");
        repo.Run("mv", "old", "new");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["rebase", "--autostash", "main"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        var todoPath = Path.Combine(repo.RepoPath, ".git", "rebase-merge", "git-rebase-todo");
        File.AppendAllText(todoPath, $"pick {addition} Add target\n");
        var local = collision ? "new/target.local" : "new/other.local";
        repo.WriteFile(local, "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var todo = File.ReadAllBytes(todoPath);
        var stashPath = Path.Combine(repo.RepoPath, ".git", "rebase-merge", "autostash");
        var stash = File.ReadAllText(stashPath);
        var ops = new MergeOps(repo.Runner);

        Task RunAsync() => skip ? ops.SkipAsync(repo.RepoPath, RepoState.Rebasing) : ops.ContinueAsync(repo.RepoPath, RepoState.Rebasing);
        if (collision)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(RunAsync);
            Assert.Contains("new/target.local", error.Message);
            Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
            Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
            Assert.Equal(todo, File.ReadAllBytes(todoPath));
            Assert.Equal(stash, File.ReadAllText(stashPath));
        }
        else
        {
            await RunAsync();
        }

        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, local)));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task SeparatePendingDeleteAndAdd_ProtectsLaterRelocatedAddition(bool skip, bool collision)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("branch", "delete");
        repo.Run("branch", "move-add");
        repo.Run("branch", "target");
        repo.Run("switch", "delete");
        repo.Run("rm", "--", "old/tracked.txt");
        repo.Commit("Delete");
        var deletion = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "move-add");
        repo.WriteFile("new/tracked.txt", "tracked\n");
        repo.Commit("Add moved");
        var addition = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "target");
        repo.WriteFile("old/target.local", "incoming\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Add target");
        var target = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.Run("switch", "-c", "feature");
        repo.WriteFile("conflict.txt", "feature\n");
        repo.Commit("Conflict");
        repo.WriteFile("later.txt", "later\n");
        repo.Commit("Later");
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("switch", "feature");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["rebase", "main"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        var todoPath = Path.Combine(repo.RepoPath, ".git", "rebase-merge", "git-rebase-todo");
        File.WriteAllText(todoPath, $"pick {deletion} Delete\npick {addition} Add moved\npick {target} Add target\n");
        var local = collision ? "new/target.local" : "new/other.local";
        repo.WriteFile(local, "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var todo = File.ReadAllBytes(todoPath);
        var ops = new MergeOps(repo.Runner);

        Task RunAsync() => skip ? ops.SkipAsync(repo.RepoPath, RepoState.Rebasing) : ops.ContinueAsync(repo.RepoPath, RepoState.Rebasing);
        if (collision)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(RunAsync);
            Assert.Contains("new/target.local", error.Message);
            Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
            Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
            Assert.Equal(todo, File.ReadAllBytes(todoPath));
        }
        else
        {
            repo.Run("config", "merge.directoryRenames", "true");
            await RunAsync();
            Assert.Equal("incoming\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
        }

        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, local)));
    }
}
