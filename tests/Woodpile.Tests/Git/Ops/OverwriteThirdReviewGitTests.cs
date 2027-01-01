using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class OverwriteThirdReviewGitTests
{
    private const string OldText = "shared line one\nshared line two\nshared line three\nold line four\nold line five\nold line six\n";
    private const string NewText = "shared line one\nshared line two\nshared line three\nnew content four is very long\nnew content five is very long\nnew content six is very long\n";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rebase_UnmodeledStrategyRefusesWhenLocalFilesExist(bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Conflict");
        repo.WriteFile("later.txt", "later\n");
        repo.Commit("Later");
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("switch", "side");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["rebase", "-Xignore-all-space", "main"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("unrelated.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var todoPath = Path.Combine(repo.RepoPath, ".git", "rebase-merge", "git-rebase-todo");
        var todo = File.ReadAllBytes(todoPath);
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? ops.SkipAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken) : ops.ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("could not be checked", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal(todo, File.ReadAllBytes(todoPath));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "unrelated.local")));
    }

    [Theory]
    [InlineData("cherry-pick")]
    [InlineData("revert")]
    [InlineData("rebase")]
    public async Task Skip_DiscardsStagedRenameBeforeCheckingPendingCommit(string operation)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.WriteFile("conflict.txt", "base\n");
        if (operation == "revert")
        {
            repo.WriteFile("old/target.local", "incoming\n");
            repo.Run("add", "-f", "--", "old/target.local");
        }

        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        if (operation == "revert")
        {
            repo.Run("rm", "--", "old/target.local");
            repo.Commit("Delete target");
        }
        else
        {
            repo.WriteFile("conflict.txt", "side\n");
            repo.Commit("Conflict");
        }

        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        if (operation == "revert")
        {
            repo.WriteFile("conflict.txt", "side\n");
            repo.Commit("Conflict");
        }
        else
        {
            repo.WriteFile("old/target.local", "incoming\n");
            repo.Run("add", "-f", "--", "old/target.local");
            repo.Commit("Add target");
        }

        var last = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        if (operation == "revert")
        {
            repo.Run("rm", "--", "old/target.local");
        }

        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        if (operation == "rebase")
        {
            repo.Run("switch", "side");
        }

        string[] command = operation switch
        {
            "revert" => ["revert", last, first],
            "rebase" => ["rebase", "main"],
            _ => ["cherry-pick", first, last],
        };
        var result = await repo.Runner.RunAsync(repo.RepoPath, command, new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.Run("mv", "old", "new");
        repo.WriteFile("new/target.local", "local bytes\n");
        var state = operation switch
        {
            "revert" => RepoState.Reverting,
            "rebase" => RepoState.Rebasing,
            _ => RepoState.CherryPicking,
        };

        await new MergeOps(repo.Runner).SkipAsync(repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
        Assert.Equal("incoming\n", File.ReadAllText(Path.Combine(repo.RepoPath, "old", "target.local")));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Rebase_ResetBeforePickRefusesUncertainReplay(bool resetToAddition, bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("branch", "rename");
        repo.Run("switch", "-c", "addition");
        repo.WriteFile("old/target.local", "incoming\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Addition");
        var addition = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "rename");
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        var rename = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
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
        File.WriteAllText(todoPath, $"reset {(resetToAddition ? addition : rename)}\npick {(resetToAddition ? rename : addition)} Next\n");
        repo.WriteFile("new/target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var todo = File.ReadAllBytes(todoPath);
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? ops.SkipAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken) : ops.ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("could not be checked", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal(todo, File.ReadAllBytes(todoPath));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Theory]
    [InlineData("merge")]
    [InlineData("continue")]
    [InlineData("skip")]
    public async Task RenameThreshold_ProtectsRelocatedFile(string operation)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", OldText);
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        if (operation != "merge")
        {
            repo.WriteFile("conflict.txt", "side\n");
            repo.Commit("Conflict");
        }

        repo.WriteFile("old/target.local", "incoming\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Target");
        repo.Run("switch", "main");
        repo.Run("mv", "old", "new");
        repo.WriteFile("new/tracked.txt", NewText);
        if (operation != "merge")
        {
            repo.WriteFile("conflict.txt", "main\n");
        }

        repo.Commit("Rename");
        if (operation == "merge")
        {
            repo.Run("config", "branch.main.mergeOptions", "-Xfind-renames=20%");
        }
        else
        {
            repo.Run("switch", "side");
            var result = await repo.Runner.RunAsync(repo.RepoPath, ["rebase", "-Xfind-renames=20%", "main"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
            Assert.NotEqual(0, result.ExitCode);
            repo.WriteFile("conflict.txt", "resolved\n");
            repo.Run("add", "--", "conflict.txt");
            Assert.Contains("find-renames=20%", File.ReadAllText(Path.Combine(repo.RepoPath, ".git", "rebase-merge", "strategy_opts")));
        }

        repo.WriteFile("new/target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => operation switch
        {
            "merge" => ops.MergeAsync(repo.RepoPath, "side", cancellationToken: TestContext.Current.CancellationToken),
            "continue" => ops.ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken),
            _ => ops.SkipAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken),
        });

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }
}
