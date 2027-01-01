using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class OverwriteSecondReviewGitTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rebase_EarlierRenameProtectsLaterAddition(bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("branch", "rename");
        repo.Run("switch", "-c", "feature");
        repo.WriteFile("conflict.txt", "feature\n");
        repo.Commit("Conflict");
        repo.WriteFile("old/target.local", "feature\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Target");
        repo.Run("switch", "rename");
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        var rename = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("switch", "feature");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["rebase", "main"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        var todoPath = Path.Combine(repo.RepoPath, ".git", "rebase-merge", "git-rebase-todo");
        File.WriteAllText(todoPath, $"pick {rename} Rename\n" + File.ReadAllText(todoPath));
        repo.WriteFile("new/target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var todo = File.ReadAllBytes(todoPath);
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? ops.SkipAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken) : ops.ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(todo, File.ReadAllBytes(todoPath));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Fact]
    public async Task RebaseAutostash_PendingRenameProtectsRelocatedAddition()
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("branch", "rename");
        repo.Run("switch", "-c", "feature");
        repo.WriteFile("conflict.txt", "feature\n");
        repo.Commit("Conflict");
        repo.WriteFile("later.txt", "later\n");
        repo.Commit("Later");
        repo.Run("switch", "rename");
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        var rename = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("switch", "feature");
        repo.WriteFile("old/target.local", "stashed\n");
        repo.Run("add", "-f", "--", "old/target.local");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["rebase", "--autostash", "main"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        var todoPath = Path.Combine(repo.RepoPath, ".git", "rebase-merge", "git-rebase-todo");
        File.AppendAllText(todoPath, $"pick {rename} Rename\n");
        repo.WriteFile("new/target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var todo = File.ReadAllBytes(todoPath);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(todo, File.ReadAllBytes(todoPath));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Fact]
    public async Task Sequencer_LargeRenameCandidateSetRefusesBeforeMutation()
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Conflict");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        for (var index = 0; index < 1001; index++)
        {
            repo.WriteFile($"bulk/file-{index:D4}.txt", "data\n");
        }

        repo.Commit("Bulk");
        var bulk = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["cherry-pick", first, bulk], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("unrelated.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var indexBefore = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var todo = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("could not be checked", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(indexBefore, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal(todo, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo")));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "unrelated.local")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Merge_NoDirectoryRenameDoesNotRefuse(bool disableRenames)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        if (!disableRenames)
        {
            repo.WriteFile("old/keep.txt", "keep\n");
        }

        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("old/target.local", "incoming\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Side");
        repo.Run("switch", "main");
        Directory.CreateDirectory(Path.Combine(repo.RepoPath, "new"));
        repo.Run("mv", "old/tracked.txt", "new/tracked.txt");
        repo.Commit("Move file");
        if (disableRenames)
        {
            repo.Run("config", "merge.renames", "false");
        }

        repo.WriteFile("new/target.local", "local bytes\n");
        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "side", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
        Assert.Equal("incoming\n", File.ReadAllText(Path.Combine(repo.RepoPath, "old", "target.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sequencer_AdditionAfterKnownRenameStaysInOldDirectory(bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Conflict");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        var rename = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("old/target.local", "new tracked file\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Recreate old");
        var addition = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["cherry-pick", first, rename, addition], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("new/target.local", "local bytes\n");
        var ops = new MergeOps(repo.Runner);

        if (skip)
        {
            await ops.SkipAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken);
        }
        else
        {
            await ops.ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken);
        }

        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
        Assert.Equal("new tracked file\n", File.ReadAllText(Path.Combine(repo.RepoPath, "old", "target.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rebase_LaterRenameProtectsEarlierAddition(bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("branch", "rename");
        repo.Run("switch", "-c", "feature");
        repo.WriteFile("conflict.txt", "feature\n");
        repo.Commit("Conflict");
        repo.WriteFile("old/target.local", "feature\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Target");
        repo.Run("switch", "rename");
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        var rename = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("switch", "feature");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["rebase", "main"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        var todoPath = Path.Combine(repo.RepoPath, ".git", "rebase-merge", "git-rebase-todo");
        File.AppendAllText(todoPath, $"pick {rename} Rename\n");
        repo.WriteFile("new/target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var todo = File.ReadAllBytes(todoPath);
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? ops.SkipAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken) : ops.ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal(todo, File.ReadAllBytes(todoPath));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MergeAutostash_RenameRelocatesMergedAddition(bool commitButton)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("old/target.local", "incoming\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Side");
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("mv", "old", "new");
        repo.Run("config", "merge.autostash", "true");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["merge", "side"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("new/target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => commitButton
            ? new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, "Merge", cancellationToken: TestContext.Current.CancellationToken) : new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Merging, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
        Assert.NotEmpty(repo.Run("rev-parse", "--verify", "MERGE_AUTOSTASH").StandardOutput);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RebaseAutostash_ProtectsRelocatedAddition(bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "feature");
        repo.WriteFile("conflict.txt", "feature\n");
        repo.Commit("Feature");
        repo.Run("switch", "main");
        repo.Run("mv", "old", "new");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("switch", "feature");
        repo.WriteFile("old/target.local", "stashed\n");
        repo.Run("add", "-f", "--", "old/target.local");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["rebase", "--autostash", "main"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("new/target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? ops.SkipAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken) : ops.ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Fact]
    public async Task StartingRebase_ProtectsRelocatedAddition()
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "feature");
        repo.WriteFile("old/target.local", "feature\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Feature");
        repo.Run("switch", "main");
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        repo.Run("switch", "feature");
        repo.WriteFile("new/target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).RebaseAsync(repo.RepoPath, "main", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }
}
