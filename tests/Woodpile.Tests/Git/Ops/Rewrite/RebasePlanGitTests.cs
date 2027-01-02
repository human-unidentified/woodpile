using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RebasePlanGitTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunAsync_Reorder_KeepsFilesAndBackup()
    {
        using var repo = new TempRepo();
        var commits = CreateIndependentCommits(repo);
        var originalHead = Head(repo);

        var result = await RunAsync(repo, commits[0], Pick(commits[2]), Pick(commits[1]), Pick(commits[3]));

        Assert.False(result.HasConflicts);
        Assert.Equal(["Base", "Two", "One", "Three"], Subjects(repo));
        Assert.Equal(Tree(repo, originalHead), Tree(repo, "HEAD"));
        Assert.Equal(originalHead, result.Backup.Sha);
        Assert.Equal(originalHead, repo.Run("rev-parse", result.Backup.RefName).StandardOutput.Trim());
        Assert.False(Directory.Exists(MessageFolder(repo)));
    }

    [Fact]
    public async Task RunAsync_SquashThree_MakesOneCommitWithExactMessage()
    {
        using var repo = new TempRepo();
        var commits = CreateIndependentCommits(repo);
        var tree = Tree(repo, "HEAD");
        const string message = "Всё вместе\n\n#123 is not a comment\n\n\n  indented\n";

        await RunAsync(repo, commits[0], Pick(commits[1]), Fixup(commits[2]), Fixup(commits[3], message));

        Assert.Equal(["Base", "Всё вместе"], Subjects(repo));
        Assert.Equal(tree, Tree(repo, "HEAD"));
        Assert.Equal("Всё вместе\n\n#123 is not a comment\n\n  indented", (await repo.ReadHeadMessageAsync()).TrimEnd());
    }

    [Fact]
    public async Task RunAsync_RewordDropAndSquashAtRoot_KeepsAuthor()
    {
        using var repo = new TempRepo();
        var commits = CreateIndependentCommits(repo);
        repo.Run("commit", "--amend", "--no-edit", "--author=Ann Example <ann@example.com>");
        commits[3] = Head(repo);

        await RunAsync(repo, null, Pick(commits[0]), Fixup(commits[1], "Root"), Drop(commits[2]), Pick(commits[3], "New three"));

        Assert.Equal(["Root", "New three"], Subjects(repo));
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "two.txt")));
        Assert.True(File.Exists(Path.Combine(repo.RepoPath, "one.txt")));
        Assert.Equal("Ann Example", repo.Run("log", "-1", "--format=%an").StandardOutput.Trim());
    }

    [Fact]
    public async Task RunAsync_CommitDroppedOntoAnOlderOne_KeepsTheOrderOfTheWindow()
    {
        using var repo = new TempRepo();
        var commits = CreateIndependentCommits(repo);
        var tree = Tree(repo, "HEAD");
        var editor = new RebaseEditor(await new RebaseRangeReader(repo.Runner).ReadDownToAsync(repo.RepoPath, commits[1], Token));

        editor.SquashInto(0, 2);
        var plan = editor.ToPlan();
        await RunAsync(repo, plan.BaseSha, [.. plan.Steps]);

        Assert.Equal(["Base", "One", "Two"], Subjects(repo));
        Assert.Equal("One\n\nThree", repo.Run("log", "-1", "--format=%B", "HEAD^").StandardOutput.Trim());
        Assert.Equal(tree, Tree(repo, "HEAD"));
    }

    [Fact]
    public async Task RunAsync_DropOldest_Works()
    {
        using var repo = new TempRepo();
        var commits = CreateIndependentCommits(repo);

        await RunAsync(repo, commits[0], Drop(commits[1]), Pick(commits[2]), Pick(commits[3]));

        Assert.Equal(["Base", "Two", "Three"], Subjects(repo));
    }

    [Fact]
    public async Task RunAsync_DirtyWorkingCopy_KeepsLocalChanges()
    {
        using var repo = new TempRepo();
        var commits = CreateIndependentCommits(repo);
        repo.WriteFile("base.txt", "local edit\n");
        repo.WriteFile("new.txt", "untracked\n");

        await RunAsync(repo, commits[0], Pick(commits[2]), Pick(commits[1]), Pick(commits[3]));

        Assert.Equal("local edit\n", ReadText(repo, "base.txt"));
        Assert.Equal("untracked\n", ReadText(repo, "new.txt"));
        Assert.Empty(repo.Run("stash", "list").StandardOutput);
    }

    [Fact]
    public async Task RunAsync_UntrackedFileInTheWay_RefusesAndChangesNothing()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base\n");
        repo.Commit("Base");
        repo.WriteFile("secret.txt", "old\n");
        repo.Commit("Add secret");
        repo.Run("rm", "secret.txt");
        repo.Commit("Remove secret");
        repo.WriteFile(".gitignore", "secret.txt\n");
        repo.Commit("Ignore secret");
        repo.WriteFile("secret.txt", "only copy\n");
        var commits = Commits(repo);
        var head = Head(repo);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RunAsync(repo, commits[0], Pick(commits[1]), Pick(commits[3]), Pick(commits[2])));

        Assert.Equal("only copy\n", ReadText(repo, "secret.txt"));
        Assert.Equal(head, Head(repo));
        Assert.Empty(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, Token));
    }

    [Fact]
    public async Task RunAsync_Conflict_KeepsBackupAndAbortRestoresEverything()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        var commits = Commits(repo);
        repo.WriteFile("local.txt", "one\n");
        repo.Run("add", "local.txt");

        var result = await RunAsync(repo, commits[0], Pick(commits[2], "Third first"), Pick(commits[1]), Pick(commits[3]));

        Assert.True(result.HasConflicts);
        Assert.Equal(commits[3], result.Backup.Sha);
        await new MergeOps(repo.Runner).AbortAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);
        Assert.Equal(commits[3], Head(repo));
        Assert.Equal("four\n", ReadText(repo, "file.txt"));
        Assert.Equal("one\n", ReadText(repo, "local.txt"));
    }

    [Fact]
    public async Task RunAsync_ContinueAfterConflict_StillSetsMessage()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        var commits = Commits(repo);

        var result = await RunAsync(repo, commits[1], Drop(commits[2]), Pick(commits[3], "Resolved\n\n#1 body"));
        Assert.True(result.HasConflicts);
        repo.WriteFile("file.txt", "four\n");
        repo.Run("add", "file.txt");
        await new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);

        Assert.Equal(["First", "Second", "Resolved"], Subjects(repo));
        Assert.Equal("Resolved\n\n#1 body", (await repo.ReadHeadMessageAsync()).TrimEnd());
        Assert.Equal("four\n", ReadText(repo, "file.txt"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_SkipAfterConflict_DoesNotRenameThePreviousCommit(bool fromRoot)
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        var commits = Commits(repo);

        var result = fromRoot
            ? await RunAsync(repo, null, Drop(commits[0]), Pick(commits[1], "Lost"), Drop(commits[2]), Drop(commits[3]))
            : await RunAsync(repo, commits[1], Drop(commits[2]), Pick(commits[3], "Lost"));
        Assert.True(result.HasConflicts);
        await new MergeOps(repo.Runner).SkipAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);

        Assert.DoesNotContain("Lost", Subjects(repo));
        if (!fromRoot)
        {
            Assert.Equal(commits[1], Head(repo));
        }
    }

    [Fact]
    public async Task RunAsync_SkipOfTheFirstCommitAtRoot_KeepsTheNewMessageOfTheNextOne()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        var commits = Commits(repo);

        var result = await RunAsync(repo, null, Pick(commits[1]), Pick(commits[0], "New text"), Drop(commits[2]), Drop(commits[3]));
        Assert.True(result.HasConflicts);
        await new MergeOps(repo.Runner).SkipAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);

        Assert.Equal(["New text"], Subjects(repo));
    }

    [Fact]
    public async Task RunAsync_CommitThatBecomesEmpty_KeepsItWithNewMessage()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base\n");
        repo.Commit("Base");
        repo.Run("commit", "--allow-empty", "-m", "Empty");
        repo.WriteFile("one.txt", "one\n");
        repo.Commit("One");
        var commits = Commits(repo);

        await RunAsync(repo, commits[0], Pick(commits[2]), Pick(commits[1], "Still empty"));

        Assert.Equal(["Base", "One", "Still empty"], Subjects(repo));
    }

    [Fact]
    public async Task RunAsync_CommitAddedAfterThePlan_StopsWithoutLosingIt()
    {
        using var repo = new TempRepo();
        var commits = CreateIndependentCommits(repo);
        var plan = new RebasePlan(commits[0], [Pick(commits[2]), Pick(commits[1]), Pick(commits[3])]);
        var operations = new RebasePlanOps(repo.Runner)
        {
            BeforeRebaseForTests = () =>
            {
                repo.WriteFile("late.txt", "late\n");
                repo.Commit("Late");
            },
        };

        await Assert.ThrowsAsync<GitException>(() =>
            operations.RunAsync(repo.RepoPath, plan, AppExecutableLocator.Locate(), cancellationToken: Token));
        Assert.Equal(["Base", "One", "Two", "Three", "Late"], Subjects(repo));
        Assert.Equal(RepoState.Clean, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath, cancellationToken: Token));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new RebasePlanOps(repo.Runner).RunAsync(repo.RepoPath, plan, AppExecutableLocator.Locate(), cancellationToken: Token));
    }

    [Fact]
    public async Task RunAsync_MergeInRange_Refuses()
    {
        using var repo = new TempRepo();
        var commits = CreateIndependentCommits(repo);
        repo.Run("switch", "-c", "side", commits[1]);
        repo.WriteFile("side.txt", "side\n");
        repo.Commit("Side");
        repo.Run("switch", "-");
        repo.Run("merge", "--no-edit", "side");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(repo, commits[0], Pick(commits[1])));

        Assert.Contains("Merge commits", exception.Message);
    }

    [Fact]
    public async Task RunAsync_DuringAnotherRebase_Refuses()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        var commits = Commits(repo);
        Assert.True((await RunAsync(repo, commits[1], Drop(commits[2]), Pick(commits[3], "Message"))).HasConflicts);

        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(repo, commits[0], Pick(commits[1])));

        Assert.NotEmpty(Directory.GetFiles(MessageFolder(repo)));
    }

    [Fact]
    public async Task RunAsync_FailedHook_KeepsMessageForContinue()
    {
        using var repo = new TempRepo();
        var commits = CreateIndependentCommits(repo);
        var hook = Path.Combine(repo.RepoPath, ".git", "hooks", "commit-msg");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(hook, "#!/bin/sh\nexit 1\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var result = await RunAsync(repo, commits[2], Pick(commits[3], "New three"));
        Assert.True(result.HasConflicts);
        File.Delete(hook);
        await new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);

        Assert.Equal(["Base", "One", "Two", "New three"], Subjects(repo));
    }

    [Fact]
    public async Task RunAsync_ContinueWithIgnoredFileOnDisk_Works()
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "bin/\n");
        repo.Commit("Ignore");
        CreateConflictingCommits(repo);
        var commits = Commits(repo);
        repo.WriteFile("bin/app.dll", "built\n");

        var result = await RunAsync(repo, commits[1], Drop(commits[2]), Pick(commits[3], "Resolved"), Pick(commits[4], "Last"));
        Assert.True(result.HasConflicts);
        repo.WriteFile("file.txt", "three\n");
        repo.Run("add", "file.txt");
        await new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);

        Assert.Equal(["Ignore", "First", "Resolved", "Last"], Subjects(repo));
        Assert.Equal("built\n", ReadText(repo, "bin/app.dll"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_FolderRenameMovesLater_KeepsIgnoredFile(bool drop)
    {
        using var repo = new TempRepo();
        repo.WriteFile("old/a.txt", "a\na\na\n");
        repo.WriteFile("old/b.txt", "b\nb\nb\n");
        repo.Commit("Base");
        repo.Run("mv", "old", "new");
        repo.Commit("Rename");
        repo.WriteFile("new/secret.txt", "tracked\n");
        repo.Commit("Add");
        repo.WriteFile("z.txt", "z\n");
        repo.Commit("Z");
        repo.WriteFile(".git/info/exclude", "old/secret.txt\n");
        repo.WriteFile("old/secret.txt", "only copy\n");
        var commits = Commits(repo);

        var problem = "none";
        try
        {
            await RunAsync(repo, commits[0], drop
                ? [Drop(commits[1]), Pick(commits[2]), Pick(commits[3])]
                : [Pick(commits[2]), Pick(commits[1]), Pick(commits[3])]);
        }
        catch (InvalidOperationException exception)
        {
            problem = exception.Message;
        }

        Assert.True(ReadText(repo, "old/secret.txt") == "only copy\n", problem + repo.Run("status").StandardOutput);
    }

    [Fact]
    public async Task RunAsync_HiddenEdit_Stays()
    {
        using var repo = new TempRepo();
        CreateFourCommits(repo);
        repo.WriteFile("other.txt", "x\n");
        repo.Commit("Other");
        var commits = Commits(repo);
        repo.Run("update-index", "--skip-worktree", "file.txt");
        repo.WriteFile("file.txt", "hidden\n");
        try
        {
            await RunAsync(repo, commits[2], Pick(commits[4]), Pick(commits[3]));
        }
        catch (Exception exception) when (exception is InvalidOperationException or GitException)
        {
        }

        Assert.Equal("hidden\n", ReadText(repo, "file.txt"));
    }

    [Fact]
    public async Task RunAsync_LinkedWorktreeWithOddName_SetsMessages()
    {
        using var repo = new TempRepo();
        var commits = CreateIndependentCommits(repo);
        var folder = repo.RepoPath + " it's $(x) %A% ё";
        repo.Run("worktree", "add", "-b", "side", folder);
        try
        {
            await new RebasePlanOps(repo.Runner).RunAsync(
                folder,
                new RebasePlan(commits[0], [Pick(commits[2], "pick 1234567\n\nexec calc\n$(id) `id` ' \" \\"), Pick(commits[1]), Pick(commits[3], "-m")]),
                AppExecutableLocator.Locate(), cancellationToken: Token);
            Assert.Equal(["Base", "pick 1234567", "One", "-m"],
                repo.Run("log", "--reverse", "--format=%s", "side").StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Equal(commits[3], Head(repo));
        }
        finally
        {
            repo.Run("worktree", "remove", "--force", folder);
        }
    }

    [Fact]
    public async Task RunAsync_ShallowRoot_Refuses()
    {
        using var repo = new TempRepo();
        var commits = CreateIndependentCommits(repo);
        File.WriteAllText(Path.Combine(repo.RepoPath, ".git", "shallow"), commits[1] + "\n");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RunAsync(repo, null, Pick(commits[1], "New one"), Pick(commits[2]), Pick(commits[3])));
        Assert.Equal(commits[3], Head(repo));
    }

    private static void CreateConflictingCommits(TempRepo repo)
    {
        foreach (var text in new[] { "First", "Second", "Third" })
        {
            repo.WriteFile("file.txt", text + "\n");
            repo.Commit(text);
        }

        repo.WriteFile("last.txt", "last\n");
        repo.Commit("Last one");
    }

    private static Task<RewriteOperationResult> RunAsync(TempRepo repo, string? baseSha, params RebaseStep[] steps) =>
        new RebasePlanOps(repo.Runner).RunAsync(
            repo.RepoPath, new RebasePlan(baseSha, steps), AppExecutableLocator.Locate(), cancellationToken: Token);

    private static RebaseStep Pick(string sha, string? message = null) => new(sha, RebaseAction.Pick, message);

    private static RebaseStep Fixup(string sha, string? message = null) => new(sha, RebaseAction.Fixup, message);

    private static RebaseStep Drop(string sha) => new(sha, RebaseAction.Drop);

    private static string Tree(TempRepo repo, string revision) =>
        repo.Run("rev-parse", $"{revision}^{{tree}}").StandardOutput.Trim();

    private static string MessageFolder(TempRepo repo) => Path.Combine(repo.RepoPath, ".git", "woodpile", "rebase");

    private static string[] Commits(TempRepo repo) =>
        repo.Run("rev-list", "--reverse", "HEAD").StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    private static string[] CreateIndependentCommits(TempRepo repo)
    {
        foreach (var name in new[] { "Base", "One", "Two", "Three" })
        {
            repo.WriteFile($"{name.ToLowerInvariant()}.txt", $"{name}\n");
            repo.Commit(name);
        }

        return Commits(repo);
    }
}
