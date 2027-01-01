using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class OverwriteFourthReviewGitTests
{
    private const string OldText = "shared line one\nshared line two\nshared line three\nold line four\nold line five\nold line six\n";
    private const string NewText = "shared line one\nshared line two\nshared line three\nnew content four is very long\nnew content five is very long\nnew content six is very long\n";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RebaseAutostash_PrestartProtectsRelocatedLocalAddition(bool collision)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "feature");
        repo.WriteFile("feature.txt", "feature\n");
        repo.Commit("Feature");
        repo.Run("switch", "main");
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        repo.Run("switch", "feature");
        repo.Run("config", "rebase.autostash", "true");
        repo.WriteFile("old/target.local", "stashed\n");
        repo.Run("add", "-f", "--", "old/target.local");
        var local = collision ? "new/target.local" : "new/other.local";
        repo.WriteFile(local, "ignored bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));

        if (collision)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => new MergeOps(repo.Runner).RebaseAsync(repo.RepoPath, "main", cancellationToken: TestContext.Current.CancellationToken));
            Assert.Contains("new/target.local", error.Message);
            Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
            Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
            Assert.False(Directory.Exists(Path.Combine(repo.RepoPath, ".git", "rebase-merge")));
        }
        else
        {
            await new MergeOps(repo.Runner).RebaseAsync(repo.RepoPath, "main", cancellationToken: TestContext.Current.CancellationToken);
        }

        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, local)));
    }

    [Fact]
    public async Task HistoryEditAutostash_PrestartProtectsRelocatedLocalAddition()
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.Commit("Base");
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        var rename = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("new/target.local", "stashed\n");
        repo.Run("add", "-f", "--", "new/target.local");
        repo.WriteFile("old/target.local", "ignored bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new RewriteOps(repo.Runner).DropAsync(repo.RepoPath, rename, AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("old/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "old", "target.local")));
    }

    [Fact]
    public async Task HistoryEdit_DropOfAFolderRename_ProtectsTheIgnoredFileInTheOldFolder()
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.Commit("Base");
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        var rename = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("new/target.local", "tracked bytes\n");
        repo.Run("add", "-f", "--", "new/target.local");
        repo.Commit("Add a file in the new folder");
        repo.WriteFile("old/target.local", "ignored bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;

        var error = await Record.ExceptionAsync(
            () => new RewriteOps(repo.Runner).DropAsync(repo.RepoPath, rename, AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "old", "target.local")));
        Assert.Contains("old/target.local", Assert.IsType<InvalidOperationException>(error).Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
    }

    [Theory]
    [InlineData("odd\\r")]
    [InlineData("odd\\nname")]
    public async Task Rebase_RenamedFolderWithALineBreakInItsName_ProtectsTheIgnoredFile(string folder)
    {
        using var repo = new TempRepo();
        repo.Run("config", "core.protectNTFS", "false");
        // Windows cannot write such a folder, so "git fast-import" makes the commits. The folder "odd" stays.
        var input = $"""
            commit refs/heads/main
            mark :1
            committer Test <test@example.com> 1700000000 +0000
            data 0
            M 100644 inline .gitignore
            data 8
            *.local

            M 100644 inline odd/keep.txt
            data 4
            keep
            M 100644 inline "{folder}/tracked.txt"
            data 7
            tracked

            commit refs/heads/upstream
            mark :2
            committer Test <test@example.com> 1700000001 +0000
            data 0
            from :1
            M 100644 inline "{folder}/target.local"
            data 8
            incoming

            commit refs/heads/main
            mark :3
            committer Test <test@example.com> 1700000002 +0000
            data 0
            from :1
            R "{folder}/tracked.txt" new/tracked.txt

            """.ReplaceLineEndings("\n");
        await repo.Runner.RunAsync(repo.RepoPath, ["fast-import", "--quiet", "--force"], new GitOptions { StandardInput = input }, cancellationToken: TestContext.Current.CancellationToken);
        repo.Run("reset", "--quiet", "--hard", "main");
        repo.WriteFile("new/target.local", "ignored bytes\n");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new OverwriteCheck(repo.Runner).ForRebaseAsync(repo.RepoPath, "upstream", forkPoint: null, CancellationToken.None));

        Assert.Contains("new/target.local", error.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MergeAutostash_PrestartProtectsRelocatedLocalAddition(bool collision)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        repo.Run("switch", "main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main");
        repo.Run("config", "merge.autostash", "true");
        repo.WriteFile("old/target.local", "stashed\n");
        repo.Run("add", "-f", "--", "old/target.local");
        var local = collision ? "new/target.local" : "new/other.local";
        repo.WriteFile(local, "ignored bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));

        if (collision)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "side", cancellationToken: TestContext.Current.CancellationToken));
            Assert.Contains("new/target.local", error.Message);
            Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
            Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        }
        else
        {
            await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "side", cancellationToken: TestContext.Current.CancellationToken);
        }

        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, local)));
    }

    [Theory]
    [InlineData("merge.renames", "20%")]
    [InlineData("merge.renames", "0.2")]
    [InlineData("diff.renames", "20%")]
    public async Task MergeConfigRenameThresholdProtectsRelocatedFile(string setting, string threshold)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", OldText);
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("old/target.local", "incoming\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Target");
        repo.Run("switch", "main");
        repo.Run("mv", "old", "new");
        repo.WriteFile("new/tracked.txt", NewText);
        repo.Commit("Rename");
        repo.Run("config", setting, threshold);
        repo.WriteFile("new/target.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "side", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Theory]
    [InlineData("merge_autostash")]
    [InlineData("branch_mergeoptions")]
    public async Task MergeAutostash_ProtectsRelocatedFileAtThreshold(string setting)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", OldText);
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.Run("mv", "old", "new");
        repo.WriteFile("new/tracked.txt", NewText);
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Side");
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
        if (setting == "merge_autostash")
        {
            repo.Run("config", "merge.renames", "20%");
        }
        else
        {
            repo.Run("config", "branch.main.mergeOptions", "-Xfind-renames=20%");
        }

        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Merging, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
        Assert.True(File.Exists(Path.Combine(repo.RepoPath, ".git", "MERGE_HEAD")));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "2000")]
    public async Task Sequencer_LargeRenameCandidateSetNeedsNoRefusalWithoutRisk(bool localFile, string? limit)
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
        if (localFile)
        {
            repo.WriteFile("unrelated.local", "local bytes\n");
        }

        if (limit is not null)
        {
            repo.Run("config", "merge.renameLimit", limit);
        }

        await new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken);

        if (localFile)
        {
            Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "unrelated.local")));
        }
    }

    [Theory]
    [InlineData("find-renames=20%%")]
    [InlineData("find-renames=999%")]
    [InlineData("find-renames=20% ours")]
    public async Task Sequencer_MalformedRenameOptionRefusesControlled(string option)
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
        repo.WriteFile("unrelated.local", "local bytes\n");
        var opts = Path.Combine(repo.RepoPath, ".git", "sequencer", "opts");
        repo.Run("config", "--file", opts, "--replace-all", "options.strategy-option", option);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var todo = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("could not be checked", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(todo, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "sequencer", "todo")));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "unrelated.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sequencer_RecreatedSourceFolderDoesNotProduceFalseMoveEvidence(bool skip)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("branch", "delete");
        repo.Run("branch", "addition");
        repo.Run("branch", "recreate");
        repo.Run("branch", "target");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Conflict");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "delete");
        repo.Run("rm", "--", "old/tracked.txt");
        repo.Commit("Delete");
        var deletion = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "addition");
        repo.WriteFile("new/tracked.txt", "tracked\n");
        repo.Commit("Move");
        var addition = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "recreate");
        repo.WriteFile("old/keep.txt", "keep\n");
        repo.Commit("Recreate");
        var recreate = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "target");
        repo.WriteFile("old/target.local", "tracked local\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Target");
        var target = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["cherry-pick", first, deletion, recreate, addition, target], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("new/target.local", "ignored bytes\n");
        var ops = new MergeOps(repo.Runner);

        if (skip)
        {
            await ops.SkipAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken);
        }
        else
        {
            await ops.ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken);
        }

        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
        Assert.Equal("tracked local\n", File.ReadAllText(Path.Combine(repo.RepoPath, "old", "target.local")));
    }

    [Theory]
    [InlineData("squash")]
    [InlineData("merge")]
    [InlineData("unknown")]
    public async Task Rebase_TodoUnsupportedLineRefusesControlled(string kind)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "feature");
        repo.WriteFile("conflict.txt", "feature\n");
        repo.Commit("Conflict");
        var conflict = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("target.local", "incoming\n");
        repo.Run("add", "-f", "--", "target.local");
        repo.Commit("Target");
        var target = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("switch", "feature");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["rebase", "main"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("target.local", "ignored bytes\n");
        repo.WriteFile("unrelated.local", "local bytes\n");
        var todoPath = Path.Combine(repo.RepoPath, ".git", "rebase-merge", "git-rebase-todo");
        var line = kind switch
        {
            "squash" => $"squash -C {target} Target\n",
            "merge" => "merge topic\n",
            _ => "exec echo unknown\n",
        };
        File.WriteAllText(todoPath, line);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var todo = File.ReadAllBytes(todoPath);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains(kind == "squash" ? "target.local" : "could not be checked", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal(todo, File.ReadAllBytes(todoPath));
        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "target.local")));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "unrelated.local")));
    }

    [Fact]
    public async Task Rebase_QuotedStrategyOptionSplitRefusesControlled()
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "feature");
        repo.WriteFile("conflict.txt", "feature\n");
        repo.Commit("Conflict");
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("switch", "feature");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["rebase", "main"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("unrelated.local", "local bytes\n");
        File.WriteAllText(Path.Combine(repo.RepoPath, ".git", "rebase-merge", "strategy_opts"), "\"find-renames=20% ours\"\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("could not be checked", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "unrelated.local")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sequencer_CurrentResolutionRenameRelocatesLaterAddition(bool existingDest)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("old/tracked.txt", "tracked\n");
        repo.WriteFile("conflict.txt", "base\n");
        if (existingDest)
        {
            repo.WriteFile("new/other.txt", "other\n");
        }

        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        Directory.CreateDirectory(Path.Combine(repo.RepoPath, "new"));
        repo.Run("mv", "old/tracked.txt", "new/tracked.txt");
        repo.Commit("Current");
        var current = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.Run("switch", "-c", "addition");
        repo.WriteFile("old/target.local", "tracked\n");
        repo.Run("add", "-f", "--", "old/target.local");
        repo.Commit("Add target");
        var addition = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["cherry-pick", current, addition], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, result.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("new/target.local", "ignored bytes\n");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("new/target.local", error.Message);
        Assert.Equal("ignored bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, "new", "target.local")));
    }

    [Fact]
    public Task MergeAutostash_AbortResolvesLooseOrigHead() => CheckMergeAutostashAbortRefAsync(reftable: false);

    [NeedsFact(MachineAbility.GitReftable)]
    public Task MergeAutostash_AbortResolvesReftableOrigHead() => CheckMergeAutostashAbortRefAsync(reftable: true);

    private static async Task CheckMergeAutostashAbortRefAsync(bool reftable)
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
        repo.WriteFile("saved.local", "stashed\n");
        repo.Run("add", "-f", "--", "saved.local");
        var merge = await repo.Runner.RunAsync(repo.RepoPath, ["merge", "side"], new GitOptions { ThrowOnError = false });
        Assert.NotEqual(0, merge.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        repo.WriteFile("saved.local", "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var ignored = File.ReadAllBytes(Path.Combine(repo.RepoPath, "saved.local"));
        var ops = new MergeOps(repo.Runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ops.AbortAsync(repo.RepoPath, RepoState.Merging));

        Assert.Contains("saved.local", error.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(ignored, File.ReadAllBytes(Path.Combine(repo.RepoPath, "saved.local")));
        Assert.True(File.Exists(Path.Combine(repo.RepoPath, ".git", "MERGE_HEAD")));

        File.Delete(Path.Combine(repo.RepoPath, "saved.local"));
        await ops.AbortAsync(repo.RepoPath, RepoState.Merging);

        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal("stashed\n", File.ReadAllText(Path.Combine(repo.RepoPath, "saved.local")));
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, ".git", "MERGE_HEAD")));
    }
}
