using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class MergeRefusedTests
{
    [Fact]
    public async Task MergeAsync_LocalEditOfSameFile_Throws()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.Checkout("feature");
        repo.WriteFile("file.txt", "feature");
        repo.Commit("Feature change");
        repo.Checkout("main");
        repo.WriteFile("file.txt", "local edit");

        var error = await Assert.ThrowsAsync<GitException>(() =>
            new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("overwritten", error.Message);
        Assert.Equal(RepoState.Clean, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("local edit", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task MergeAsync_UnknownBranch_Throws()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");

        await Assert.ThrowsAsync<GitException>(() =>
            new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "no-such-branch", cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MergeAsync_Conflict_DoesNotThrowAndLeavesMergingState()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");

        var result = await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(RepoState.Merging, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PullWithOptionsAsync_LocalEditOfSameFile_Throws()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("file.txt", "remote");
            other.Commit("Remote change");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("file.txt", "local edit");

            await Assert.ThrowsAsync<GitException>(() =>
                new RemoteOps(repo.Runner).PullWithOptionsAsync(repo.RepoPath, new PullOptions("origin", "main"), cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal(RepoState.Clean, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PullFromUpstream_Merge_LocalEditOfSameFile_Throws()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("file.txt", "remote");
            other.Commit("Remote change");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("file.txt", "local edit");

            await Assert.ThrowsAsync<GitException>(() =>
                new RemoteOps(repo.Runner).PullWithOptionsAsync(repo.RepoPath, new PullOptions(), cancellationToken: TestContext.Current.CancellationToken));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PullFromUpstream_Merge_Conflict_DoesNotThrow()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("file.txt", "remote");
            other.Commit("Remote change");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("file.txt", "local");
            repo.Commit("Local change");

            await new RemoteOps(repo.Runner).PullWithOptionsAsync(repo.RepoPath, new PullOptions(), cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(RepoState.Merging, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }
}
