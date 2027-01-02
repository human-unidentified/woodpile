using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class MergeRemainingSafetyGitTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sequencer_SeparateDeletionAndAdditionCanRelocateLaterFile(bool lowerThreshold)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.WriteFile("old/tracked.txt", lowerThreshold
            ? "shared line one\nshared line two\nshared line three\nold line four\nold line five\nold line six\n"
            : "tracked\n");
        repo.Commit("Base");
        repo.Run("branch", "add-moved");
        repo.Run("branch", "add-target");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Conflict");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("rm", "--", "old/tracked.txt");
        repo.Commit("Delete old file");
        var deletion = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "add-moved");
        repo.WriteFile("new/tracked.txt", lowerThreshold
            ? "shared line one\nshared line two\nshared line three\nnew content four is very long\nnew content five is very long\nnew content six is very long\n"
            : "tracked\n");
        repo.Commit("Add moved file");
        var addition = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        if (lowerThreshold)
        {
            var standard = repo.Run("diff-tree", "-r", "--name-status", "--find-copies", "--find-copies-harder", first, addition).StandardOutput;
            var lower = repo.Run("diff-tree", "-r", "--name-status", "--find-copies=20%", "--find-copies-harder", first, addition).StandardOutput;
            Assert.DoesNotContain("C", standard);
            Assert.Contains("C", lower);
        }
        repo.Run("switch", "add-target");
        repo.WriteFile("old/target.local", "tracked\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Add target");
        var target = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        var result = await repo.Runner.RunAsync(repo.RepoPath, lowerThreshold ? ["cherry-pick", "-Xfind-renames=20%", first, deletion, addition, target]
                : ["cherry-pick", first, deletion, addition, target], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("new/target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var todo = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(todo, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo")));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RevertSequencer_MergeCommitUsesSelectedParent(bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "other");
        repo.WriteFile("other.txt", "other\n");
        repo.Commit("Other parent");
        repo.Run("switch", "main");
        repo.Run("switch", "-c", "source");
        repo.WriteFile("conflict.txt", "source\n");
        repo.Commit("Conflict");
        repo.Run("merge", "--no-ff", "--no-edit", "other");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var tree = repo.Run("rev-parse", "HEAD^{tree}").StandardOutput.Trim();
        repo.Run("switch", "-c", "second-parent");
        repo.WriteFile("target.local", "tracked\n");
        repo.Run("add", "-f", "--", "target.local");
        repo.Commit("Target on second parent");
        var parent = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var second = repo.Run("commit-tree", tree, "-p", first, "-p", parent, "-m", "Merge without target").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["revert", "-m", "2", first, second], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var todo = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo"));
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? ops.SkipAsync(repo.RepoPath, RepoState.Reverting, cancellationToken: TestContext.Current.CancellationToken) : ops.ContinueAsync(repo.RepoPath, RepoState.Reverting, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal(todo, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo")));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "target.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sequencer_PendingRenameRelocatesLaterAddition(bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.Commit("Base");
        repo.Run("branch", "addition");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Conflict");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        var rename = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "addition");
        repo.WriteFile("old/target.local", "tracked\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Add target");
        var addition = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["cherry-pick", first, rename, addition], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("new/target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var todo = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo"));
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? ops.SkipAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken) : ops.ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(todo, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo")));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sequencer_UnknownTodoRefusesBeforeMutation(bool skip)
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
        repo.WriteFile("other.local", "local bytes\n");
        var todoPath = Path.Combine(repo.RepoPath, ".git", "sequencer", "todo");
        File.AppendAllText(todoPath, "unknown item\n");
        var todo = File.ReadAllBytes(todoPath);
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? ops.SkipAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken) : ops.ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("could not be checked", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal(todo, File.ReadAllBytes(todoPath));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "other.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sequencer_MergeCommitUsesSelectedParent(bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "other");
        repo.WriteFile("other.txt", "other\n");
        repo.Commit("Other parent");
        repo.Run("switch", "main");
        repo.Run("switch", "-c", "source");
        repo.WriteFile("conflict.txt", "source\n");
        repo.Commit("Conflict");
        repo.Run("merge", "--no-ff", "--no-edit", "other");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("branch", "other2");
        repo.WriteFile("target.local", "tracked\n");
        repo.Run("add", "-f", "--", "target.local");
        repo.Commit("Target on first parent");
        repo.Run("switch", "other2");
        repo.WriteFile("other2.txt", "other\n");
        repo.Commit("Second other parent");
        repo.Run("switch", "source");
        repo.Run("merge", "--no-ff", "--no-edit", "other2");
        var merge = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["cherry-pick", "-m", "2", first, merge], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var todo = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo"));
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? ops.SkipAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken) : ops.ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(todo, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo")));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "target.local")));
    }

    [Theory]
    [InlineData("cherry-pick", false, true, true)]
    [InlineData("cherry-pick", true, true, true)]
    [InlineData("revert", false, true, true)]
    [InlineData("revert", true, true, true)]
    [InlineData("cherry-pick", false, false, true)]
    [InlineData("cherry-pick", true, false, true)]
    [InlineData("revert", false, false, true)]
    [InlineData("revert", true, false, true)]
    [InlineData("cherry-pick", false, true, false)]
    [InlineData("cherry-pick", true, true, false)]
    [InlineData("revert", false, true, false)]
    [InlineData("revert", true, true, false)]
    public async Task Sequencer_ChecksAllPendingSteps(string command, bool skip, bool collision, bool ignored)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", ignored ? "*.local\n" : string.Empty);
        repo.WriteFile("conflict.txt", "base\n");
        if (command == "revert")
        {
            repo.WriteFile("target.local", "tracked\n");
            repo.Run("add", "-f", "--", "target.local");
        }

        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        if (command == "revert")
        {
            repo.Run("rm", "--", "target.local");
            repo.Commit("Delete target");
        }
        else
        {
            repo.WriteFile("conflict.txt", "side\n");
            repo.Commit("Conflict");
        }

        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("middle.txt", "middle\n");
        repo.Commit("Middle");
        var middle = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        if (command == "revert")
        {
            repo.WriteFile("conflict.txt", "side\n");
            repo.Commit("Conflict");
        }
        else
        {
            repo.WriteFile("target.local", "tracked\n");
            repo.Run("add", "-f", "--", "target.local");
            repo.Commit("Add target");
        }

        var last = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        if (command == "revert")
        {
            repo.Run("rm", "--", "target.local");
            repo.WriteFile("middle.txt", "middle\n");
        }

        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        var start = command == "revert" ? last : first;
        var end = command == "revert" ? first : last;
        var result = await repo.Runner.RunAsync(repo.RepoPath, [command, start, middle, end], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        var local = collision ? "target.local" : "other.local";
        repo.WriteFile(local, "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var todo = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo"));
        var state = command == "revert" ? RepoState.Reverting : RepoState.CherryPicking;
        var ops = new MergeOps(repo.Runner);

        Task RunAsync() => skip ? ops.SkipAsync(repo.RepoPath, state) : ops.ContinueAsync(repo.RepoPath, state);
        if (collision)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(RunAsync);
            Assert.Contains("target.local", error.Message);
            Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
            Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
            Assert.Equal(todo, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo")));
        }
        else
        {
            await RunAsync();
        }

        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, local)));
    }

    [Theory]
    [InlineData("merge", "", true)]
    [InlineData("merge", "true", true)]
    [InlineData("merge", "false", true)]
    [InlineData("cherry-pick", "", true)]
    [InlineData("cherry-pick", "true", true)]
    [InlineData("cherry-pick", "false", true)]
    [InlineData("revert", "", true)]
    [InlineData("revert", "true", true)]
    [InlineData("revert", "false", true)]
    [InlineData("merge", "", false)]
    [InlineData("merge", "true", false)]
    [InlineData("merge", "false", false)]
    [InlineData("cherry-pick", "", false)]
    [InlineData("cherry-pick", "true", false)]
    [InlineData("cherry-pick", "false", false)]
    [InlineData("revert", "", false)]
    [InlineData("revert", "true", false)]
    [InlineData("revert", "false", false)]
    public async Task DirectoryRename_ProtectsRelocatedFiles(string operation, string setting, bool collision)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        if (operation == "revert")
        {
            repo.WriteFile("old/target.local", "target\n");
            repo.Run("add", "-f", "--", "old/target.local");
        }

        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        if (operation == "revert")
        {
            repo.Run("rm", "--", "old/target.local");
        }
        else
        {
            repo.WriteFile("old/target.local", "target\n");
            repo.Run("add", "-f", "--", "old/target.local");
        }

        repo.Commit("Side");
        var side = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        if (operation == "revert")
        {
            repo.Run("rm", "--", "old/target.local");
        }

        repo.Run("mv", "old", "new");
        repo.Commit("Rename directory");
        if (setting.Length > 0)
        {
            repo.Run("config", "merge.directoryRenames", setting);
        }

        var local = collision ? "new/target.local" : "new/other.local";
        repo.WriteFile(local, "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var ops = new MergeOps(repo.Runner);
        Task RunAsync() => operation switch
        {
            "merge" => ops.MergeAsync(repo.RepoPath, side),
            "cherry-pick" => ops.CherryPickAsync(repo.RepoPath, side),
            _ => ops.RevertAsync(repo.RepoPath, side),
        };

        if (collision && setting != "false")
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(RunAsync);
            Assert.Contains("new/target.local", error.Message);
            Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
            Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        }
        else
        {
            await RunAsync();
        }

        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, local)));
    }
}
