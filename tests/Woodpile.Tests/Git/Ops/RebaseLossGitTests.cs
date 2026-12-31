using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

/// <summary>"git pull --rebase" stops only before it loses changes.</summary>
[Trait("Category", "Integration")]
public sealed class RebaseLossGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly TempRepo _other = new();
    private readonly string _remotePath = RemoteTestHelpers.CreateBareRemote();

    public RebaseLossGitTests() => RemoteTestHelpers.SeedRemote(_repo, _other, _remotePath);

    public void Dispose()
    {
        _repo.Dispose();
        _other.Dispose();
        RemoteTestHelpers.DeleteDirectory(_remotePath);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpstreamThatWasResetBackwards_LosesTheRemovedCommit(bool explicitSource)
    {
        Push("a", "b");
        ForcePushWithout(1);

        var loss = await LossAsync(explicitSource);

        Assert.Equal(("origin/main", "Add b"), (loss?.Upstream, Assert.Single(loss!.Commits).Subject));
    }

    // Another ref can move with the pull, so it does not keep the commit for sure.
    [Theory]
    [InlineData("branch", "kept")]
    [InlineData("tag", "kept")]
    [InlineData("update-ref", "refs/remotes/origin/kept", "HEAD")]
    public async Task RemovedCommitThatAnotherRefHas_IsALoss(params string[] keep)
    {
        Push("a", "b");
        _repo.Run(keep);
        ForcePushWithout(1);

        var loss = await LossAsync();

        Assert.Equal("Add b", Assert.Single(loss!.Commits).Subject);
    }

    [Fact]
    public async Task RemovedCommitBelowAStackedBranch_IsALoss_WhenTheRebaseMovesThatBranch()
    {
        _repo.Run("config", "rebase.updateRefs", "true");
        Push("a", "b");
        RewrittenUpstream.Commit(_repo, "c");
        _repo.Branch("stacked");
        RewrittenUpstream.Commit(_repo, "d");
        ForcePushWithout(1);

        var loss = await LossAsync();

        Assert.Equal("Add b", Assert.Single(loss!.Commits).Subject);
    }

    [Fact]
    public async Task RemovedCommitOfARemoteBranch_IsALoss_WhenThePullMovesThatBranch()
    {
        Push("a", "b");
        _repo.Run("push", "--quiet", "origin", "main:feature");
        ForcePushWithout(1);
        _other.Run("push", "--quiet", "--force", "origin", "HEAD:feature");

        var loss = await LossAsync();

        Assert.Equal("Add b", Assert.Single(loss!.Commits).Subject);
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, true)]
    [InlineData(true, "2.32.0", true)]
    public async Task DroppedMerge_IsALoss_OnlyWithAResolutionOfItsOwn(bool conflict, string? gitVersion, bool lost)
    {
        _repo.Run("switch", "--quiet", "-c", "side");
        _repo.WriteFile(conflict ? "file.txt" : "side.txt", "side");
        _repo.Commit("Add side");
        _repo.Run("switch", "--quiet", "main");
        _repo.WriteFile(conflict ? "file.txt" : "local.txt", "local");
        _repo.Commit("Add local");
        MergeSide(_repo, "Merge side", "resolved");
        _repo.Run("push", "--quiet", "origin", "main");

        // The other clone makes the same commits again under new names and resolves in its own way.
        _other.Run("pull", "--quiet", "origin", "main");
        _other.Run("checkout", "--quiet", "-B", "side", "HEAD^2");
        _other.Run("commit", "--quiet", "--amend", "-m", "Add side again");
        _other.Run("checkout", "--quiet", "main");
        _other.Run("reset", "--quiet", "--hard", "HEAD^1");
        _other.Run("commit", "--quiet", "--amend", "-m", "Add local again");
        MergeSide(_other, "Merge side again", "resolved in the other clone");
        _other.Run("push", "--quiet", "--force", "origin", "main");

        var loss = await LossAsync(gitVersion: gitVersion);

        Assert.Equal(lost ? ["Merge side"] : [], loss?.Commits.Select(commit => commit.Subject) ?? []);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MergeOfAnUnrelatedHistory_IsNoLoss(bool conflict)
    {
        _repo.Run("checkout", "--quiet", "--orphan", "side");
        _repo.Run("rm", "--quiet", "-r", "-f", ".");
        _repo.WriteFile(conflict ? "file.txt" : "side.txt", "side");
        _repo.Commit("Add side");
        _repo.Run("checkout", "--quiet", "main");
        RewrittenUpstream.Commit(_repo, "local");
        MergeSide(_repo, "Merge side", "resolved", "--allow-unrelated-histories");

        var error = await Record.ExceptionAsync(() => PullAsync());

        Assert.IsNotType<RebaseLossException>(error);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(true, "2.32.0")]
    public async Task MergeThatTheRebaseFlattens_IsNoLoss(bool upstreamMoves, string? gitVersion)
    {
        Merge();
        if (upstreamMoves)
        {
            PushFromOther("remote");
        }

        Assert.Null(await LossAsync(gitVersion: gitVersion));
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "side.txt")));
    }

    [Fact]
    public async Task MergeWithAResolvedConflict_IsNoLoss_BecauseTheRebaseStopsThere()
    {
        _repo.Run("switch", "--quiet", "-c", "side");
        _repo.WriteFile("file.txt", "side");
        _repo.Commit("Add side");
        _repo.Run("switch", "--quiet", "main");
        _repo.WriteFile("file.txt", "local");
        _repo.Commit("Add local");
        Assert.Throws<GitException>(() => _repo.Run("merge", "--quiet", "side"));
        _repo.WriteFile("file.txt", "resolved");
        _repo.Commit("Merge side");

        var error = await Record.ExceptionAsync(() => PullAsync());

        Assert.IsNotType<RebaseLossException>(error);
    }

    [Theory]
    [InlineData("false", false, null)]
    [InlineData("false", true, null)]
    [InlineData("true", true, null)]
    [InlineData("false", false, "2.32.0")]
    [InlineData("false", true, "2.32.0")]
    public async Task MergeWithItsOwnChanges_IsALoss(string rebaseMerges, bool upstreamMoves, string? gitVersion)
    {
        _repo.Run("config", "rebase.rebaseMerges", rebaseMerges);
        Merge("own");
        if (upstreamMoves)
        {
            PushFromOther("remote");
        }

        var head = _repo.Run("rev-parse", "HEAD").StandardOutput;

        var loss = await LossAsync(gitVersion: gitVersion);

        Assert.Equal("Merge side", Assert.Single(loss!.Commits).Subject);
        Assert.Equal(head, _repo.Run("rev-parse", "HEAD").StandardOutput);
    }

    [Fact]
    public async Task MergeThatRebaseMergesDoesNotTouch_IsNoLoss()
    {
        _repo.Run("config", "rebase.rebaseMerges", "true");
        Merge("own");

        Assert.Null(await LossAsync());
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "own.txt")));
    }

    [Fact]
    public async Task ConfirmedLoss_IsRebased()
    {
        Push("a", "b");
        ForcePushWithout(1);
        var loss = await LossAsync();

        await PullAsync(confirmed: loss!.Commits.Select(commit => commit.Sha).ToList());

        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, "b.txt")));
    }

    /// <summary>Merges "side" and writes the resolution into "file.txt" when the merge stops on a conflict.</summary>
    private static void MergeSide(TempRepo repo, string message, string resolution, params string[] options)
    {
        if (Record.Exception(() => repo.Run(["merge", "--quiet", "--no-ff", "-m", message, .. options, "side"])) is not null)
        {
            repo.WriteFile("file.txt", resolution);
            repo.Commit(message);
        }
    }

    private void Push(params string[] names)
    {
        foreach (var name in names)
        {
            RewrittenUpstream.Commit(_repo, name);
        }

        _repo.Run("push", "--quiet", "origin", "main");
    }

    private void ForcePushWithout(int commits)
    {
        _other.Run("pull", "--quiet", "origin", "main");
        _other.Run("reset", "--quiet", "--hard", $"HEAD~{commits}");
        _other.Run("push", "--quiet", "--force", "origin", "main");
    }

    private void PushFromOther(string name)
    {
        RewrittenUpstream.Commit(_other, name);
        _other.Run("push", "--quiet", "origin", "main");
    }

    /// <param name="ownFile">A file that only the merge commit adds, or null.</param>
    private void Merge(string? ownFile = null)
    {
        _repo.Run("switch", "--quiet", "-c", "side");
        RewrittenUpstream.Commit(_repo, "side");
        _repo.Run("switch", "--quiet", "main");
        RewrittenUpstream.Commit(_repo, "local");
        _repo.Run("merge", "--quiet", "--no-ff", "--no-commit", "side");
        if (ownFile is not null)
        {
            _repo.WriteFile($"{ownFile}.txt", ownFile);
            _repo.Run("add", $"{ownFile}.txt");
        }

        _repo.Run("commit", "--quiet", "-m", "Merge side");
        _repo.Run("branch", "--quiet", "-D", "side");
    }

    private async Task<RebaseLoss?> LossAsync(bool explicitSource = false, string? gitVersion = null)
    {
        var error = await Record.ExceptionAsync(() => PullAsync(explicitSource, gitVersion: gitVersion));
        if (error is null)
        {
            return null;
        }

        return Assert.IsType<RebaseLossException>(error).Loss;
    }

    private async Task PullAsync(bool explicitSource = false, IReadOnlyList<string>? confirmed = null, string? gitVersion = null)
    {
        var git = await new GitLocator().LocateAsync();
        var runner = new GitRunner(git.ExecutablePath, version: GitVersion.Parse(gitVersion ?? git.Version));
        var options = explicitSource ? new PullOptions("origin", "main", Rebase: true) : new PullOptions(Rebase: true);
        await new RemoteOps(runner).PullWithOptionsAsync(_repo.RepoPath, options with { ConfirmedLosses = confirmed });
    }
}
