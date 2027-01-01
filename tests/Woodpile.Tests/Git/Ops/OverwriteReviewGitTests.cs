using Woodpile.Git.Ops;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class OverwriteReviewGitTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sequencer_IncomingRenameRelocatesEarlierAddition(bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.Commit("Base");
        repo.Run("branch", "rename");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Conflict");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("old/target.local", "tracked\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Add target");
        var addition = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "rename");
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        var rename = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["cherry-pick", first, addition, rename], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("new/target.local", "ignored bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var todo = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo"));
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? ops.SkipAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken) : ops.ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(todo, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo")));
        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sequencer_UsesSavedRenameThreshold(bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.WriteFile("old/tracked.txt", "shared line one\nshared line two\nshared line three\nold line four\nold line five\nold line six\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Conflict");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("old/target.local", "tracked\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Target");
        var next = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.Run("mv", "old", "new");
        repo.WriteFile("new/tracked.txt", "shared line one\nshared line two\nshared line three\nnew content four is very long\nnew content five is very long\nnew content six is very long\n");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Rename and change");
        var defaultRenames = repo.Run("diff-tree", "-r", "--name-status", "--find-renames", $"{first}^", "HEAD").StandardOutput;
        var lowerThreshold = repo.Run("diff-tree", "-r", "--name-status", "--find-renames=20%", $"{first}^", "HEAD").StandardOutput;
        Assert.DoesNotContain("R", defaultRenames);
        Assert.Contains("R", lowerThreshold);
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["cherry-pick", "-Xfind-renames=20%", first, next], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("new/target.local", "ignored bytes\n");
        var opts = Path.Combine(repo.RepoPath, ".git", "sequencer", "opts");
        Assert.Contains("find-renames=20%", File.ReadAllText(opts));
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var todo = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo"));
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? ops.SkipAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken) : ops.ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(todo, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo")));
        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sequencer_UnrelatedDeletionAndAdditionDoNotCreateRename(bool keepSource)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        if (keepSource)
        {
            repo.WriteFile("old/keep.txt", "keep\n");
        }
        repo.WriteFile("old/dead.txt", "dead\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Conflict");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("rm", "--", "old/dead.txt");
        repo.Commit("Delete");
        var deletion = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("new/other.txt", "unrelated\n");
        repo.Commit("Add unrelated");
        var addition = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("old/target.local", "tracked\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Target");
        var target = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["cherry-pick", first, deletion, addition, target], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("new/target.local", "ignored bytes\n");

        await new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
        Assert.Equal("tracked\n", File.ReadAllText(Path.Combine(repo.RepoPath, "old", "target.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rebase_PendingRelocatedAdditionRefuses(bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "feature");
        repo.WriteFile("conflict.txt", "feature\n");
        repo.Commit("Conflict");
        repo.WriteFile("old/target.local", "tracked\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Target");
        repo.Run("switch", "main");
        repo.Run("mv", "old", "new");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Rename and change");
        repo.Run("switch", "feature");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["rebase", "main"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("new/target.local", "ignored bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var todo = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "rebase-merge", "git-rebase-todo"));
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? ops.SkipAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken) : ops.ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal(todo, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "rebase-merge", "git-rebase-todo")));
        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Fact]
    public async Task DirectoryRename_DoesNotGuessNestedDestination()
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/sub/tracked.txt", "tracked\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("old/target.local", "tracked\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Target");
        repo.Run("switch", "main");
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        repo.WriteFile("new/sub/target.local", "ignored bytes\n");

        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "side", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "sub", "target.local")));
    }

    [Theory]
    [InlineData("nul")]
    [InlineData("size")]
    [InlineData("steps")]
    public async Task Sequencer_BoundedTodoRefusesWithoutMutation(string kind)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Conflict");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("next.txt", "next\n");
        repo.Commit("Next");
        var next = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["cherry-pick", first, next], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("other.local", "ignored bytes\n");
        var path = Path.Combine(repo.RepoPath, ".git", "sequencer", "todo");
        var addition = kind switch
        {
            "nul" => "\0",
            "size" => new string('x', 256 * 1024 + 1),
            _ => string.Concat(Enumerable.Repeat($"pick {next} next\n", 513)),
        };
        File.AppendAllText(path, addition);
        var todo = File.ReadAllBytes(path);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("could not be checked", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal(todo, File.ReadAllBytes(path));
        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "other.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MergeAutostash_ProtectsRelocatedAddition(bool commitButton)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.Run("mv", "old", "new");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Rename and change");
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("config", "merge.autostash", "true");
        repo.WriteFile("old/target.local", "stashed\n");
        repo.Run("add", "-f", "--", "old/target.local");
        var merge = await repo.Runner.RunAsync(repo.RepoPath, ["merge", "side"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, merge.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("new/target.local", "ignored bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => commitButton
            ? new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, "Merge", cancellationToken: TestContext.Current.CancellationToken) : new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, Woodpile.Git.Model.RepoState.Merging, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
        Assert.NotEmpty(repo.Run("rev-parse", "--verify", "MERGE_AUTOSTASH").StandardOutput);
    }

    [Theory]
    [InlineData("merge")]
    [InlineData("cherry-pick")]
    [InlineData("revert")]
    public async Task IncomingDirectoryRename_ProtectsRelocatedCurrentAddition(string operation)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        var before = operation == "revert" ? "new" : "old";
        var after = operation == "revert" ? "old" : "new";
        repo.WriteFile($"{before}/tracked.txt", "tracked\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.Run("mv", before, after);
        repo.Commit("Rename");
        var side = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("old/target.local", "tracked local\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Add target");
        repo.WriteFile("new/target.local", "ignored bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => operation switch
        {
            "merge" => ops.MergeAsync(repo.RepoPath, side, cancellationToken: TestContext.Current.CancellationToken),
            "cherry-pick" => ops.CherryPickAsync(repo.RepoPath, side, cancellationToken: TestContext.Current.CancellationToken),
            _ => ops.RevertAsync(repo.RepoPath, side, cancellationToken: TestContext.Current.CancellationToken),
        });

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Fact]
    public Task MergeAutostash_ResolvesLooseRef() => CheckMergeAutostashRefAsync(reftable: false);

    [NeedsFact(MachineAbility.GitReftable)]
    public Task MergeAutostash_ResolvesReftableRef() => CheckMergeAutostashRefAsync(reftable: true);

    private static async Task CheckMergeAutostashRefAsync(bool reftable)
    {
        using var repo = new TempRepo();
        if (reftable)
        {
            repo.Run("refs", "migrate", "--ref-format=reftable");
        }

        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Side");
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("config", "merge.autostash", "true");
        repo.WriteFile("target.local", "stashed\n");
        repo.Run("add", "-f", "--", "target.local");
        var merge = await repo.Runner.RunAsync(repo.RepoPath, ["merge", "side"], new GitOptions { ThrowOnError = false });
        Assert.NotEqual(0, merge.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("target.local", "ignored bytes\n");

        await Assert.ThrowsAsync<InvalidOperationException>(() => new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, "Merge"));

        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "target.local")));
        Assert.NotEmpty(repo.Run("rev-parse", "--verify", "MERGE_AUTOSTASH").StandardOutput);
    }
}
