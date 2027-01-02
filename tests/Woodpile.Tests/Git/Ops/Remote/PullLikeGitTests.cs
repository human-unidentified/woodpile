using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

/// <summary>Woodpile checks the fetched commits before "git pull". The result must be the one of "git pull" alone.</summary>
[Trait("Category", "Integration")]
public sealed class PullLikeGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly TempRepo _other = new();
    private readonly string _bare = CreateBareRemote();

    public PullLikeGitTests() => SeedRemote(_repo, _other, _bare);

    public void Dispose()
    {
        _repo.Dispose();
        _other.Dispose();
        DeleteDirectory(_bare);
    }

    [Theory]
    [InlineData("--ff-only", false, false, null)]
    [InlineData("--ff-only", true, false, null)]
    [InlineData("--no-rebase", false, false, null)]
    [InlineData("--no-rebase", true, false, null)]
    [InlineData("--rebase", false, false, null)]
    [InlineData("--rebase", true, false, null)]
    [InlineData("--no-rebase", false, true, null)]
    [InlineData("--no-rebase", true, true, null)]
    [InlineData("--rebase", false, true, null)]
    [InlineData("--rebase", true, true, null)]
    [InlineData("--no-rebase", false, false, "pull.ff=false")]
    [InlineData("--no-rebase", false, false, "pull.ff=only")]
    [InlineData("--no-rebase", true, true, "pull.ff=only")]
    [InlineData("--no-rebase", true, false, "merge.ff=only")]
    [InlineData("--rebase", true, false, "pull.ff=only")]
    [InlineData("--no-rebase", true, false, "submodule.recurse=true")]
    [InlineData("--ff-only", true, false, "remote.origin.fetch=+refs/heads/main:refs/heads/main")]
    [InlineData("--no-rebase", false, false, "remote.origin.fetch=+refs/heads/main:refs/heads/main")]
    [InlineData("--rebase", true, false, "remote.origin.fetch=+refs/heads/main:refs/heads/main")]
    public async Task Pull_GivesTheResultOfGitPull(string strategy, bool upstream, bool diverged, string? config)
    {
        Push("remote.txt", "remote");
        if (diverged)
        {
            Commit(_repo, "local.txt", "local");
        }

        if (config is not null)
        {
            // --add keeps the refspec that the clone has.
            _repo.Run("config", "--add", config.Split('=')[0], config.Split('=')[1]);
        }

        using var expected = new TempRepo();
        expected.CopyFrom(_repo.RepoPath);
        string[] source = upstream ? [] : ["--end-of-options", "origin", "main"];
        var error = Record.Exception(() => expected.Run(["pull", strategy, "--progress", .. source]));

        var actual = await Record.ExceptionAsync(() => PullAsync(strategy, upstream));

        Assert.Equal(error?.GetType(), actual?.GetType());
        // Such a refspec makes "git fetch" itself move the branch. Woodpile lets the merge move it, so the reflog differs.
        var reflog = config?.EndsWith(":refs/heads/main", StringComparison.Ordinal) != true;
        Assert.Equal(Describe(expected, reflog), Describe(_repo, reflog));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PullRebase_RemoteDroppedACommit_DoesNotBringItBack(bool upstream)
    {
        Push("dropped.txt", "dropped");
        await PullAsync("--rebase", upstream);
        Commit(_repo, "local.txt", "local");
        _other.Run("reset", "--hard", "--quiet", "HEAD~1");
        Commit(_other, "new.txt", "new");
        _other.Run("push", "--quiet", "--force", "origin", "main");

        // The rebase removes "dropped.txt", so the pull asks first.
        var asked = await Assert.ThrowsAsync<RebaseLossException>(() => PullAsync("--rebase", upstream));
        await PullAsync("--rebase", upstream, confirmed: asked.Loss.Commits.Select(commit => commit.Sha).ToList());

        Assert.Equal(
            ["Change local.txt", "Change new.txt", "Base commit"],
            _repo.Run("log", "--format=%s").StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, "dropped.txt")));
    }

    [Theory]
    [InlineData("rebase.autostash", true, true)]
    [InlineData("rebase.autostash", true, false)]
    [InlineData("rebase.autostash", false, true)]
    [InlineData("rebase.autostash", false, false)]
    [InlineData("pull.autoStash", true, true)]
    [InlineData("pull.autoStash", true, false)]
    [InlineData("pull.autoStash", false, true)]
    [InlineData("pull.autoStash", false, false)]
    public async Task PullRebase_LocalChanges_FollowTheAutostashSetting(string setting, bool autostash, bool diverged)
    {
        Push("remote.txt", "remote");
        if (diverged)
        {
            Commit(_repo, "local.txt", "local");
        }

        _repo.Run("config", setting, autostash ? "true" : "false");
        _repo.WriteFile("file.txt", "edited");

        var error = await Record.ExceptionAsync(() => PullAsync("--rebase", upstream: true));

        Assert.Equal("edited", File.ReadAllText(Path.Combine(_repo.RepoPath, "file.txt")));
        Assert.Equal(autostash, File.Exists(Path.Combine(_repo.RepoPath, "remote.txt")));
        if (autostash)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.Contains("cannot pull with rebase", Assert.IsType<GitException>(error).StandardError, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("--ff-only")]
    [InlineData("--no-rebase")]
    [InlineData("--rebase")]
    public async Task Pull_UpstreamDeletedOnTheRemote_FailsLikeGitPull(string strategy)
    {
        _other.Run("push", "--quiet", "origin", "main:side");
        _repo.Run("fetch", "--quiet");
        _repo.Run("switch", "--quiet", "-c", "side", "--track", "origin/side");
        _repo.Run("config", "fetch.prune", "true");
        _other.Run("push", "--quiet", "origin", "--delete", "side");

        var error = await Assert.ThrowsAsync<GitException>(() => PullAsync(strategy, upstream: true));

        Assert.Contains("but no such ref was fetched", error.StandardError, StringComparison.Ordinal);
        Assert.DoesNotContain("origin/side", _repo.Run("for-each-ref", "--format=%(refname:short)", "refs/remotes").StandardOutput, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--ff-only")]
    [InlineData("--no-rebase")]
    [InlineData("--rebase")]
    public async Task Pull_OneOfTwoMergeRefsDeletedOnTheRemote_GivesTheResultOfGitPull(string strategy)
    {
        Push("remote.txt", "remote");
        _repo.Run("config", "--add", "branch.main.merge", "refs/heads/gone");
        using var expected = new TempRepo();
        expected.CopyFrom(_repo.RepoPath);
        expected.Run("pull", strategy, "--progress");

        await PullAsync(strategy, upstream: true);

        Assert.Equal(Describe(expected), Describe(_repo));
    }

    [Fact]
    public async Task Pull_NoUpstream_ShowsTheHelpOfGit()
    {
        _repo.Run("switch", "--quiet", "-c", "alone");

        var error = await Assert.ThrowsAsync<GitException>(() => PullAsync("--no-rebase", upstream: true));

        Assert.Contains("There is no tracking information for the current branch.", error.StandardError, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--no-rebase")]
    [InlineData("--rebase")]
    public async Task Pull_IntoABranchWithNoCommit_TakesTheRemoteBranch(string strategy)
    {
        using var empty = new TempRepo();
        empty.Run("remote", "add", "origin", _bare);

        await PullAsync(strategy, upstream: false, empty.Runner, empty.RepoPath);

        Assert.Equal("base", File.ReadAllText(Path.Combine(empty.RepoPath, "file.txt")));
    }

    private Task PullAsync(string strategy, bool upstream, GitRunner? runner = null, string? path = null, IReadOnlyList<string>? confirmed = null)
    {
        var remotes = new RemoteOps(runner ?? _repo.Runner);
        path ??= _repo.RepoPath;
        var rebase = strategy == "--rebase";
        var fastForwardOnly = strategy == "--ff-only";
        var options = upstream
            ? new PullOptions(Rebase: rebase, FastForwardOnly: fastForwardOnly)
            : new PullOptions("origin", "main", Rebase: rebase, FastForwardOnly: fastForwardOnly);
        return remotes.PullWithOptionsAsync(path, options with { ConfirmedLosses = confirmed });
    }

    private static string Describe(TempRepo repo, bool reflog = true) =>
        repo.Run("log", "--topo-order", "--format=%s|%b|%T").StandardOutput
        + repo.Run("log", "-1", "--format=%P").StandardOutput.Trim().Split(' ').Length
        + (reflog ? repo.Run("reflog", "--format=%gs").StandardOutput : string.Empty)
        + repo.Run("status", "--porcelain=v2", "--branch").StandardOutput.Split('\n').Single(line => line.StartsWith("# branch.ab", StringComparison.Ordinal));

    private void Push(string path, string content)
    {
        Commit(_other, path, content);
        _other.Run("push", "--quiet", "origin", "main");
    }

    private static void Commit(TempRepo repo, string path, string content)
    {
        repo.WriteFile(path, content);
        repo.Commit($"Change {path}");
    }
}
