using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class BranchDeleteGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _worktree;
    private readonly string _tip;

    public BranchDeleteGitTests()
    {
        _repo.WriteFile("file.txt", "base\n");
        _repo.Commit("Base");
        _repo.Run("switch", "--quiet", "-c", "topic");
        _repo.WriteFile("file.txt", "one\n");
        _repo.Commit("One");
        _repo.Run("branch", "middle");
        _repo.WriteFile("file.txt", "two\n");
        _repo.Commit("Two");
        _tip = Sha("HEAD");
        _repo.Checkout("main");
        _repo.WriteFile("file.txt", "main\n");
        _repo.Commit("Main");
        // Inside ".git", so the folder goes away with the repository.
        _worktree = Path.Combine(_repo.RepoPath, ".git", "other tree");
    }

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task ForceDelete_BranchMovedAfterTheBackup_KeepsTheNewCommit()
    {
        var newer = _repo.Run("commit-tree", "-p", _tip, "-m", "Newer", _tip + "^{tree}").StandardOutput.Trim();
        var operations = OperationsWithBackupHook(() => _repo.Run("update-ref", "refs/heads/topic", newer));

        var error = await Record.ExceptionAsync(() => operations.DeleteAsync(_repo.RepoPath, "topic", force: true, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(newer, FindSha("refs/heads/topic"));
        Assert.Equal(
            "Branch 'topic' changed and was not deleted. Refresh and try again.",
            Assert.IsType<InvalidOperationException>(error).Message);
        Assert.Equal(_tip, Assert.Single(await ListBackupsAsync()).Sha);
    }

    [Theory]
    [InlineData("main tree", "topic", "is checked out in")]
    [InlineData("other tree", "topic", "is checked out in")]
    [InlineData("rebase", "topic", "is used by a rebase in")]
    [InlineData("rebase --apply", "topic", "is used by a rebase in")]
    [InlineData("rebase --update-refs", "middle", "is used by a rebase in")]
    [InlineData("bisect", "topic", "is used by a bisect in")]
    [InlineData("rebase in main tree", "topic", "is used by a rebase in")]
    public async Task ForceDelete_BranchInUse_IsRefusedLikeGitDoes(string use, string branch, string reason)
    {
        var folder = use.Contains("main tree", StringComparison.Ordinal) ? _repo.RepoPath : _worktree;
        if (folder == _worktree)
        {
            _repo.Run("worktree", "add", "--quiet", "--detach", _worktree);
        }

        _repo.Run("-C", folder, "switch", "--quiet", "topic");
        if (use.StartsWith("rebase", StringComparison.Ordinal))
        {
            var option = use.Contains("--", StringComparison.Ordinal) ? use["rebase ".Length..] : "--merge";
            Assert.Throws<GitException>(() => _repo.Run("-C", folder, "rebase", option, "main"));
        }
        else if (use == "bisect")
        {
            _repo.Run("-C", folder, "bisect", "start", "topic", "topic~2");
        }

        var before = Sha("refs/heads/" + branch);
        Assert.Contains(
            "delete branch",
            Assert.Throws<GitException>(() => _repo.Run("branch", "-D", branch)).StandardError,
            StringComparison.Ordinal);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new BranchOps(_repo.Runner).DeleteAsync(_repo.RepoPath, branch, force: true, cancellationToken: TestContext.Current.CancellationToken));

        Assert.StartsWith($"Branch '{branch}' {reason} worktree '", error.Message, StringComparison.Ordinal);
        Assert.Contains(Path.GetFileName(folder), error.Message, StringComparison.Ordinal);
        Assert.Equal(before, FindSha("refs/heads/" + branch));
        Assert.Empty(await ListBackupsAsync());
    }

    [Theory]
    [InlineData("main tree", false, "is checked out in")]
    [InlineData("main tree", true, "is checked out in")]
    [InlineData("other tree", false, "is checked out in")]
    [InlineData("other tree", true, "is checked out in")]
    [InlineData("rebase", true, "is used by a rebase in")]
    [InlineData("bisect", true, "is used by a bisect in")]
    public async Task Delete_BranchInUseUnderAnotherCase_IsRefused(string use, bool force, string reason)
    {
        // "git switch Topic" leaves this state on a file system that ignores case.
        _repo.Run("config", "core.ignorecase", "true");
        _repo.Run("merge", "--quiet", "-s", "ours", "-m", "Merge", "topic");
        if (use == "rebase")
        {
            _repo.WriteFile(".git/rebase-merge/head-name", "refs/heads/Topic\n");
        }
        else if (use == "bisect")
        {
            _repo.WriteFile(".git/BISECT_START", "Topic\n");
            _repo.WriteFile(".git/BISECT_LOG", string.Empty);
        }
        else
        {
            var folder = use == "main tree" ? _repo.RepoPath : _worktree;
            if (folder == _worktree)
            {
                _repo.Run("worktree", "add", "--quiet", "--detach", _worktree);
            }

            _repo.Run("-C", folder, "symbolic-ref", "HEAD", "refs/heads/Topic");
        }

        var error = await Record.ExceptionAsync(
            () => new BranchOps(_repo.Runner).DeleteAsync(_repo.RepoPath, "topic", force, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(_tip, FindSha("refs/heads/topic"));
        Assert.StartsWith(
            $"Branch 'topic' {reason} worktree '",
            Assert.IsType<InvalidOperationException>(error).Message,
            StringComparison.Ordinal);
        Assert.Empty(await ListBackupsAsync());
    }

    [Fact]
    public async Task ForceDelete_CaseIsSignificant_DeletesTheBranchThatDiffersByCase()
    {
        _repo.Run("config", "core.ignorecase", "false");
        _repo.Run("symbolic-ref", "HEAD", "refs/heads/Topic");

        await new BranchOps(_repo.Runner).DeleteAsync(_repo.RepoPath, "topic", force: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(FindSha("refs/heads/topic"));
    }

    [Fact]
    public async Task ForceDelete_FromAnotherWorktree_RefusesTheBranchOfTheMainTree()
    {
        _repo.Run("worktree", "add", "--quiet", "--detach", _worktree);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new BranchOps(_repo.Runner).DeleteAsync(_worktree, "main", force: true, cancellationToken: TestContext.Current.CancellationToken));

        Assert.NotNull(FindSha("refs/heads/main"));
        Assert.Empty(await ListBackupsAsync());
    }

    [Fact]
    public async Task ForceDelete_RemovesOnlyTheConfigOfTheBranch()
    {
        _repo.Run("config", "branch.topic.description", "Mine");
        _repo.Run("config", "branch.topic.remote", ".");
        _repo.Run("config", "branch.topic.x.description", "Other");
        _repo.Run("pack-refs", "--all");
        var output = new List<string>();

        await new BranchOps(_repo.Runner).DeleteAsync(_repo.RepoPath, "topic", force: true, output.Add, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(FindSha("refs/heads/topic"));
        Assert.Equal(
            "branch.topic.x.description Other",
            _repo.Run("config", "--local", "--get-regexp", "^branch\\.").StandardOutput.Trim());
        Assert.Contains(output, line => line.StartsWith("Deleted branch topic (was ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForceDelete_Cancel_StopsOnlyBeforeTheBackup(bool afterBackup)
    {
        using var source = new CancellationTokenSource();
        var operations = OperationsWithBackupHook(source.Cancel);
        if (!afterBackup)
        {
            source.Cancel();
        }

        var error = await Record.ExceptionAsync(
            () => operations.DeleteAsync(_repo.RepoPath, "topic", force: true, cancellationToken: source.Token));

        if (afterBackup)
        {
            Assert.Null(error);
            Assert.Null(FindSha("refs/heads/topic"));
            Assert.Equal(_tip, Assert.Single(await ListBackupsAsync()).Sha);
        }
        else
        {
            Assert.IsAssignableFrom<OperationCanceledException>(error);
            Assert.Equal(_tip, FindSha("refs/heads/topic"));
            Assert.Empty(await ListBackupsAsync());
        }
    }

    [Fact]
    public async Task ForceDelete_LockedRef_KeepsTheBranchAndNoBackup()
    {
        _repo.WriteFile(".git/refs/heads/topic.lock", string.Empty);

        await Assert.ThrowsAsync<GitException>(
            () => new BranchOps(_repo.Runner).DeleteAsync(_repo.RepoPath, "topic", force: true, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(_tip, FindSha("refs/heads/topic"));
        Assert.Empty(await ListBackupsAsync());
    }

    [Fact]
    public async Task ForceDelete_MissingBranch_ReportsTheErrorOfGit()
    {
        var error = await Assert.ThrowsAsync<GitException>(
            () => new BranchOps(_repo.Runner).DeleteAsync(_repo.RepoPath, "absent", force: true, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("'absent' not found", error.StandardError, StringComparison.Ordinal);
        Assert.Empty(await ListBackupsAsync());
    }

    [Fact]
    public async Task ForceDelete_SymbolicBranch_KeepsItsTarget()
    {
        _repo.Run("symbolic-ref", "refs/heads/alias", "refs/heads/topic");

        await new BranchOps(_repo.Runner).DeleteAsync(_repo.RepoPath, "alias", force: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(FindSha("refs/heads/alias"));
        Assert.Equal(_tip, FindSha("refs/heads/topic"));
    }

    [Fact]
    public async Task ForceDelete_NameWithDash_Succeeds()
    {
        _repo.Run("update-ref", "refs/heads/-x", _tip);

        await new BranchOps(_repo.Runner).DeleteAsync(_repo.RepoPath, "-x", force: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(FindSha("refs/heads/-x"));
        Assert.Equal(_tip, Assert.Single(await ListBackupsAsync()).Sha);
    }

    [Fact]
    public async Task ForceDelete_BranchWithMissingCommit_Succeeds()
    {
        _repo.WriteFile(".git/refs/heads/broken", "1234567890123456789012345678901234567890\n");

        await new BranchOps(_repo.Runner).DeleteAsync(_repo.RepoPath, "broken", force: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, ".git", "refs", "heads", "broken")));
        Assert.Empty(await ListBackupsAsync());
    }

    [Fact]
    public async Task ForceDelete_BisectStartWithoutARunningBisect_Succeeds()
    {
        _repo.WriteFile(".git/BISECT_START", "topic\n");

        await new BranchOps(_repo.Runner).DeleteAsync(_repo.RepoPath, "topic", force: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(FindSha("refs/heads/topic"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForceDelete_BranchWithATagObject_BacksUpItsCommit(bool locked)
    {
        _repo.Run("tag", "-a", "-m", "Tag", "v1", "topic");
        var tag = Sha("refs/tags/v1");
        _repo.WriteFile(".git/refs/heads/tagged", tag + "\n");
        var operations = new BranchOps(_repo.Runner);
        if (locked)
        {
            _repo.WriteFile(".git/refs/heads/tagged.lock", string.Empty);
            await Assert.ThrowsAsync<GitException>(() => operations.DeleteAsync(_repo.RepoPath, "tagged", force: true, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(tag, Sha("refs/heads/tagged"));
            Assert.Empty(await ListBackupsAsync());
            return;
        }

        await operations.DeleteAsync(_repo.RepoPath, "tagged", force: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, ".git", "refs", "heads", "tagged")));
        Assert.Equal(_tip, Assert.Single(await ListBackupsAsync()).Sha);
    }

    private BranchOps OperationsWithBackupHook(Action afterBackup) =>
        new(new GitRunner(_repo.Runner.ExecutablePath, new CallbackLog(entry =>
        {
            if (entry.Arguments.Contains("--create-reflog"))
            {
                afterBackup();
            }
        })));

    private Task<IReadOnlyList<RewriteBackup>> ListBackupsAsync() =>
        new RewriteOps(_repo.Runner).ListBackupsAsync(_repo.RepoPath);

    private string Sha(string revision) => _repo.Run("rev-parse", revision).StandardOutput.Trim();

    private string? FindSha(string refName) =>
        _repo.Run("for-each-ref", "--format=%(objectname)", refName).StandardOutput.Trim() is { Length: > 0 } sha ? sha : null;

    private sealed class CallbackLog(Action<CommandLogEntry> callback) : ICommandLog
    {
        public void Log(CommandLogEntry entry) => callback(entry);
    }
}
