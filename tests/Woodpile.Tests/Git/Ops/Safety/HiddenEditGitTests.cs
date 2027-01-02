using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class HiddenEditGitTests
{
    private const string Name = "my файл";

    [Theory]
    [InlineData(false, "tracked")]
    [InlineData(true, "tracked")]
    [InlineData(true, "untracked")]
    public async Task Stash_WithAnEditedMarkedFile_Refuses(bool includeUntracked, string otherChange)
    {
        using var repo = CreateRepo();
        EditMarked(repo);
        repo.WriteFile(otherChange == "tracked" ? "keep" : "new.txt", "changed\n");

        await AssertRefusedAsync(
            repo, () => new StashOps(repo.Runner).CreateAsync(repo.RepoPath, includeUntracked: includeUntracked), Name);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("d/f")]
    public async Task Stash_WithAMarkedPathThatChangedItsKind_Refuses(string marked)
    {
        using var repo = CreateRepo();
        repo.Run("update-index", "--assume-unchanged", "--", marked);
        if (marked == "a")
        {
            File.Delete(FullPath(repo, "a"));
            repo.WriteFile("a/new.txt", "mine\n");
        }
        else
        {
            Directory.Delete(FullPath(repo, "d"), recursive: true);
            repo.WriteFile("d", "mine\n");
        }

        repo.WriteFile("keep", "changed\n");

        await AssertRefusedAsync(repo, () => new StashOps(repo.Runner).CreateAsync(repo.RepoPath), marked);
    }

    [Theory]
    [InlineData("unchanged")]
    [InlineData("deleted")]
    [InlineData("committed with CRLF")]
    [InlineData("checked out with CRLF")]
    [InlineData("skip-worktree")]
    [InlineData("both marks")]
    public async Task Stash_ThatLosesNothingInAMarkedFile_Runs(string state)
    {
        using var repo = CreateRepo();
        if (state == "committed with CRLF")
        {
            repo.WriteFile(Name, "one\r\ntwo\r\n");
            repo.Commit("CRLF");
            repo.Run("config", "core.autocrlf", "true");
        }
        else if (state == "checked out with CRLF")
        {
            repo.Run("config", "core.autocrlf", "true");
            repo.WriteFile(Name, "old\r\n");
        }

        if (state != "skip-worktree")
        {
            repo.Run("update-index", "--assume-unchanged", "--", Name);
        }

        if (state is "skip-worktree" or "both marks")
        {
            repo.Run("update-index", "--skip-worktree", "--", Name);
            repo.WriteFile(Name, "mine\n");
        }
        else if (state == "deleted")
        {
            File.Delete(FullPath(repo, Name));
        }

        var expected = File.Exists(FullPath(repo, Name)) ? File.ReadAllText(FullPath(repo, Name)) : null;
        repo.WriteFile("keep", "changed\n");

        await new StashOps(repo.Runner).CreateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEmpty(repo.Run("stash", "list").StandardOutput);
        if (expected is not null)
        {
            Assert.Equal(expected, File.ReadAllText(FullPath(repo, Name)));
        }
    }

    [Theory]
    [InlineData("merge", "change")]
    [InlineData("merge no fast-forward", "change")]
    [InlineData("squash", "change")]
    [InlineData("pull", "change")]
    [InlineData("merge", "delete")]
    [InlineData("merge", "renamed here")]
    public async Task Merge_ThatWritesAnEditedMarkedFile_Refuses(string operation, string incoming)
    {
        using var repo = CreateDivergedRepo(incoming);
        var path = incoming == "renamed here" ? "renamed" : Name;
        EditMarked(repo, path);

        await AssertRefusedAsync(repo, () => MergeAsync(repo, operation), path);
    }

    [Theory]
    [InlineData("merge")]
    [InlineData("pull")]
    public async Task Merge_ThatDoesNotWriteTheEditedMarkedFile_Runs(string operation)
    {
        using var repo = CreateDivergedRepo("other file");
        EditMarked(repo);

        await MergeAsync(repo, operation);

        Assert.True(File.Exists(FullPath(repo, "side.txt")));
        Assert.Equal("mine\n", File.ReadAllText(FullPath(repo, Name)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Restore_WithAnEditedMarkedFile_Refuses(bool stashLocalChanges, bool otherChange)
    {
        using var repo = CreateRepo();
        var ops = new RewriteOps(repo.Runner);
        var backup = await ops.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        EditMarked(repo);
        if (otherChange)
        {
            repo.WriteFile("keep", "changed\n");
        }

        var scan = await ops.ScanRestoreAsync(repo.RepoPath, backup.RefName, stashLocalChanges, TestContext.Current.CancellationToken);

        Assert.Contains(Name, scan.Refusal, StringComparison.Ordinal);
        await AssertRefusedAsync(repo, () => ops.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges), Name);
    }

    [Fact]
    public async Task Restore_WithAnUnchangedMarkedFile_Runs()
    {
        using var repo = CreateRepo();
        var ops = new RewriteOps(repo.Runner);
        var backup = await ops.CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        repo.Run("update-index", "--assume-unchanged", "--", Name);
        repo.WriteFile("keep", "changed\n");

        await ops.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEmpty(repo.Run("stash", "list").StandardOutput);
    }

    [Theory]
    [InlineData("HEAD", "change")]
    [InlineData("HEAD~1", "change")]
    [InlineData("HEAD", "folder")]
    public async Task HardReset_ThatLosesAnEditedMarkedFile_Refuses(string target, string edit)
    {
        using var repo = CreateRepo();
        repo.WriteFile("keep", "2\n");
        repo.Commit("Second");
        var marked = Name;
        if (edit == "folder")
        {
            repo.Run("update-index", "--assume-unchanged", "--", Name);
            File.Delete(FullPath(repo, Name));
            repo.WriteFile($"{Name}/new.txt", "mine\n");
        }
        else
        {
            EditMarked(repo);
        }

        var ops = new HardResetOps(await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken), new FakeBin());

        var scan = await ops.ScanAsync(target, TestContext.Current.CancellationToken);

        Assert.Contains(marked, scan.Refusal, StringComparison.Ordinal);
        await AssertRefusedAsync(repo, () => ops.ResetAsync(target, scan.Files), marked);
    }

    [Fact]
    public async Task HardReset_WithAnUnchangedMarkedFile_Runs()
    {
        using var repo = CreateRepo();
        repo.Run("update-index", "--assume-unchanged", "--", Name);
        repo.WriteFile("keep", "changed\n");
        var ops = new HardResetOps(await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken), new FakeBin());

        await ops.ResetAsync("HEAD", [], TestContext.Current.CancellationToken);

        Assert.Equal("1\n", File.ReadAllText(FullPath(repo, "keep")));
    }

    // "writer": the commit of "side" that changes the marked file. git then loses the edits, or refuses with no hint.
    [Theory]
    [InlineData("rebase", "first", false)]
    [InlineData("rebase", "none", false)]
    [InlineData("rebase", "first", true)]
    [InlineData("rebase", "none", true)]
    [InlineData("merge", "first", false)]
    [InlineData("cherry-pick", "first", false)]
    [InlineData("cherry-pick", "second", true)]
    [InlineData("revert", "first", false)]
    [InlineData("revert", "second", true)]
    [InlineData("am", "first", false)]
    [InlineData("am", "second", false)]
    [InlineData("squash", "first", false)]
    public async Task AbortOrSkip_ThatCannotKeepAnEditedMarkedFile_Refuses(string operation, string writer, bool skip)
    {
        using var repo = CreateRepo();
        var state = await StopOnConflictAsync(repo, operation, writer);
        EditMarked(repo);
        var ops = new MergeOps(repo.Runner);

        await AssertRefusedAsync(
            repo,
            () => skip ? ops.SkipAsync(repo.RepoPath, state) : ops.AbortAsync(repo.RepoPath, state),
            Name);
    }

    [Theory]
    [InlineData("merge", "none", false)]
    [InlineData("cherry-pick", "none", false)]
    [InlineData("cherry-pick", "first", true)]
    [InlineData("revert", "none", false)]
    [InlineData("revert", "first", true)]
    [InlineData("am", "none", false)]
    [InlineData("am", "first", true)]
    [InlineData("squash", "none", false)]
    public async Task AbortOrSkip_ThatDoesNotWriteTheEditedMarkedFile_Runs(string operation, string writer, bool skip)
    {
        using var repo = CreateRepo();
        var state = await StopOnConflictAsync(repo, operation, writer);
        EditMarked(repo);
        var ops = new MergeOps(repo.Runner);

        await (skip ? ops.SkipAsync(repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken) : ops.AbortAsync(repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("mine\n", File.ReadAllText(FullPath(repo, Name)));
    }

    [Theory]
    [InlineData("rebase")]
    [InlineData("merge")]
    public async Task Abort_WithAnUnchangedMarkedFile_Runs(string operation)
    {
        using var repo = CreateRepo();
        var state = await StopOnConflictAsync(repo, operation, "first");
        repo.Run("update-index", "--assume-unchanged", "--", Name);

        await new MergeOps(repo.Runner).AbortAsync(repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(File.Exists(Path.Combine(repo.RepoPath, ".git", "MERGE_HEAD")));
        Assert.False(Directory.Exists(Path.Combine(repo.RepoPath, ".git", "rebase-merge")));
    }

    [Fact]
    public async Task Stash_WithAnUnchangedMarkedSymbolicLink_Runs()
    {
        using var repo = CreateRepo();
        repo.Run("config", "core.symlinks", "true");
        try
        {
            File.CreateSymbolicLink(FullPath(repo, "link"), "keep");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // This machine cannot create symbolic links.
            return;
        }

        repo.Commit("Link");
        repo.Run("update-index", "--assume-unchanged", "--", "link");
        repo.WriteFile(Name, "changed\n");

        await new StashOps(repo.Runner).CreateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEmpty(repo.Run("stash", "list").StandardOutput);
    }

    // git itself protects the marked file here. The tests notice a new git version or a new flag that does not.
    [Theory]
    [InlineData("rebase", "--assume-unchanged")]
    [InlineData("rebase", "--skip-worktree")]
    [InlineData("rebase own", "--assume-unchanged")]
    [InlineData("rebase own", "--skip-worktree")]
    [InlineData("cherry-pick", "--assume-unchanged")]
    [InlineData("cherry-pick", "--skip-worktree")]
    [InlineData("revert", "--assume-unchanged")]
    [InlineData("revert", "--skip-worktree")]
    [InlineData("checkout", "--assume-unchanged")]
    [InlineData("checkout", "--skip-worktree")]
    [InlineData("stash apply", "--assume-unchanged")]
    [InlineData("stash apply", "--skip-worktree")]
    [InlineData("drop", "--assume-unchanged")]
    [InlineData("drop", "--skip-worktree")]
    public async Task OtherCommands_KeepAnEditedMarkedFile(string way, string flag)
    {
        using var repo = CreateRepoForOtherCommands(way, way == "rebase own" ? "side.txt" : "set.txt");
        MarkAndEditSetFile(repo, flag);

        await Record.ExceptionAsync(() => RunOtherCommandAsync(repo, way));

        Assert.Equal(LocalEdit, File.ReadAllText(FullPath(repo, "set.txt")));
    }

    [Theory]
    [InlineData("reword", "--assume-unchanged")]
    [InlineData("reword", "--skip-worktree")]
    [InlineData("drop", "--assume-unchanged")]
    [InlineData("drop", "--skip-worktree")]
    [InlineData("rebase", "--assume-unchanged")]
    [InlineData("rebase", "--skip-worktree")]
    [InlineData("merge", "--assume-unchanged")]
    [InlineData("merge", "--skip-worktree")]
    [InlineData("pull rebase", "--assume-unchanged")]
    [InlineData("pull rebase", "--skip-worktree")]
    public async Task Autostash_KeepsAnEditedMarkedFile(string way, string flag)
    {
        using var repo = CreateRepoForOtherCommands(way, "side.txt");
        repo.Run("config", "rebase.autoStash", "true");
        repo.Run("config", "merge.autoStash", "true");
        MarkAndEditSetFile(repo, flag);
        repo.WriteFile("other.txt", "other edit\n");

        await Record.ExceptionAsync(() => RunOtherCommandAsync(repo, way));

        Assert.Equal(LocalEdit, File.ReadAllText(FullPath(repo, "set.txt")));
        Assert.Equal("other edit\n", File.ReadAllText(FullPath(repo, "other.txt")));
    }

    private const string LocalEdit = "MY LOCAL EDIT\n";

    private static TempRepo CreateRepoForOtherCommands(string way, string sideFile)
    {
        var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile("set.txt", "base\n");
        repo.WriteFile("other.txt", "base\n");
        repo.Commit("Base");
        repo.Branch("side");
        repo.Run("config", "branch.main.remote", ".");
        repo.Run("config", "branch.main.merge", "refs/heads/side");
        repo.Checkout("side");
        repo.WriteFile(sideFile, "side\n");
        repo.Commit("Side");
        repo.Checkout("main");
        repo.WriteFile("own.txt", "own\n");
        repo.Commit("Own");
        if (way is "revert" or "rebase own" or "drop" or "reword")
        {
            repo.WriteFile("set.txt", "main\n");
            repo.Commit("Set");
        }

        if (way == "stash apply")
        {
            repo.WriteFile("set.txt", "stashed\n");
            repo.Run("stash", "push", "--quiet");
        }

        return repo;
    }

    private static void MarkAndEditSetFile(TempRepo repo, string flag)
    {
        repo.Run("update-index", flag, "set.txt");
        repo.WriteFile("set.txt", LocalEdit);
    }

    private static Task RunOtherCommandAsync(TempRepo repo, string way)
    {
        var merges = new MergeOps(repo.Runner);
        var rewrites = new RewriteOps(repo.Runner);
        string Sha(string revision) => repo.Run("rev-parse", revision).StandardOutput.Trim();
        return way switch
        {
            "rebase" or "rebase own" => merges.RebaseAsync(repo.RepoPath, "side"),
            "cherry-pick" => merges.CherryPickAsync(repo.RepoPath, Sha("side")),
            "revert" => merges.RevertAsync(repo.RepoPath, Sha("HEAD")),
            "merge" => merges.MergeAsync(repo.RepoPath, "side"),
            "checkout" => new BranchOps(repo.Runner).CheckoutAsync(repo.RepoPath, "side"),
            "stash apply" => new StashOps(repo.Runner).ApplyAsync(repo.RepoPath, "stash@{0}"),
            "drop" => rewrites.DropAsync(repo.RepoPath, Sha("HEAD~1"), AppExecutableLocator.Locate()),
            "reword" => rewrites.RewordAsync(repo.RepoPath, Sha("HEAD~1"), "New message", AppExecutableLocator.Locate()),
            "pull rebase" => new RemoteOps(repo.Runner).PullWithOptionsAsync(repo.RepoPath, new PullOptions(Rebase: true)),
            _ => throw new ArgumentOutOfRangeException(nameof(way), way, null),
        };
    }

    private static TempRepo CreateRepo()
    {
        var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile(Name, "old\n");
        repo.WriteFile("a", "old\n");
        repo.WriteFile("d/f", "1\n");
        repo.WriteFile("keep", "1\n");
        repo.Commit("Base");
        return repo;
    }

    // "main" and "side" each have their own commit, so a merge cannot fast-forward.
    private static TempRepo CreateDivergedRepo(string incoming)
    {
        var repo = CreateRepo();
        repo.Branch("side");
        repo.Run("config", "branch.main.remote", ".");
        repo.Run("config", "branch.main.merge", "refs/heads/side");
        repo.Checkout("side");
        if (incoming == "delete")
        {
            repo.Run("rm", "--quiet", "--", Name);
        }
        else
        {
            repo.WriteFile(incoming == "other file" ? "side.txt" : Name, "side\n");
        }

        repo.Commit("Side");
        repo.Checkout("main");
        if (incoming == "renamed here")
        {
            repo.Run("mv", "--", Name, "renamed");
        }
        else
        {
            repo.WriteFile("main.txt", "main\n");
        }

        repo.Commit("Main");
        return repo;
    }

    // The operation applies two commits, or one merge of both, and stops on a conflict in "keep".
    private static async Task<RepoState> StopOnConflictAsync(TempRepo repo, string operation, string writer)
    {
        repo.Branch("side");
        repo.Checkout("side");
        repo.WriteFile(writer == "first" ? Name : "a", "side\n");
        repo.Commit("First");
        repo.WriteFile("keep", "side\n");
        if (writer == "second")
        {
            repo.WriteFile(Name, "second\n");
        }

        repo.Commit("Second");
        if (operation != "revert")
        {
            repo.Checkout("main");
            repo.WriteFile("keep", "main\n");
            repo.Commit("Main");
        }

        var ops = new MergeOps(repo.Runner);
        switch (operation)
        {
            case "rebase":
                repo.Checkout("side");
                await ops.RebaseAsync(repo.RepoPath, "main");
                return RepoState.Rebasing;
            case "merge":
                await ops.MergeAsync(repo.RepoPath, "side");
                return RepoState.Merging;
            case "squash":
                await ops.MergeAsync(repo.RepoPath, "side", MergeMode.Squash);
                return RepoState.Clean;
            case "cherry-pick":
                await RunToConflictAsync(repo, "cherry-pick", "side~1", "side");
                return RepoState.CherryPicking;
            case "revert":
                repo.WriteFile("keep", "later\n");
                repo.Commit("Later");
                await RunToConflictAsync(repo, "revert", "--no-edit", "HEAD~2", "HEAD~1");
                return RepoState.Reverting;
            default:
                var patches = Path.Combine(repo.RepoPath, ".git", "patches");
                repo.Run("format-patch", "--quiet", "-2", "side", "-o", patches);
                await RunToConflictAsync(repo, ["am", "--3way", .. Directory.GetFiles(patches).Order(StringComparer.Ordinal)]);
                return RepoState.ApplyingPatches;
        }
    }

    private static async Task RunToConflictAsync(TempRepo repo, params string[] arguments) =>
        await repo.Runner.RunAsync(repo.RepoPath, arguments, new GitOptions { ThrowOnError = false });

    private static Task MergeAsync(TempRepo repo, string operation) => operation switch
    {
        "pull" => new RemoteOps(repo.Runner).PullWithOptionsAsync(repo.RepoPath, new PullOptions()),
        "merge no fast-forward" => new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "side", MergeMode.NoFastForward),
        "squash" => new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "side", MergeMode.Squash),
        _ => new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "side"),
    };

    private static void EditMarked(TempRepo repo, string path = Name)
    {
        repo.Run("update-index", "--assume-unchanged", "--", path);
        repo.WriteFile(path, "mine\n");
    }

    private static string FullPath(TempRepo repo, string path) => Path.Combine(repo.RepoPath, path);

    private static async Task AssertRefusedAsync(TempRepo repo, Func<Task> operation, string named)
    {
        var before = Snapshot(repo);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(operation);

        Assert.StartsWith("No files were changed.", error.Message, StringComparison.Ordinal);
        Assert.Contains("assume-unchanged", error.Message, StringComparison.Ordinal);
        Assert.Contains("git update-index --no-assume-unchanged", error.Message, StringComparison.Ordinal);
        Assert.Contains(named, error.Message, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot(repo));
    }

    private static string Snapshot(TempRepo repo)
    {
        var files = Directory.EnumerateFiles(repo.RepoPath, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(repo.RepoPath, path).Replace('\\', '/'))
            .Where(path => !path.StartsWith(".git/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(path => $"{path}={File.ReadAllText(Path.Combine(repo.RepoPath, path))}");
        return string.Join('\n', files)
            + repo.Run("rev-parse", "HEAD").StandardOutput
            + repo.Run("ls-files", "-v", "-s").StandardOutput
            + repo.Run("stash", "list").StandardOutput;
    }
}
