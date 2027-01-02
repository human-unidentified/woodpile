using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class BranchOpsTests
{
    [Fact]
    public async Task CreateAndCheckoutBranch_UpdatesHead()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var operations = new BranchOps(repo.Runner);

        await operations.CreateAsync(repo.RepoPath, "feature/demo", cancellationToken: TestContext.Current.CancellationToken);
        await operations.CheckoutAsync(repo.RepoPath, "feature/demo", TestContext.Current.CancellationToken);

        var head = repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim();
        Assert.Equal("feature/demo", head);
    }

    [Fact]
    public async Task CreateAndCheckoutBranch_AtStartPoint_UpdatesHeadInOneCommand()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First commit");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("file.txt", "two");
        repo.Commit("Second commit");
        var operations = new BranchOps(repo.Runner);

        await operations.CreateAndCheckoutAsync(repo.RepoPath, "feature/demo", first, TestContext.Current.CancellationToken);

        Assert.Equal("feature/demo", repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim());
        Assert.Equal(first, repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
    }

    [Fact]
    public async Task CreateBranch_AtStartPoint_CreatesFromThatCommit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First commit");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("file.txt", "two");
        repo.Commit("Second commit");
        var operations = new BranchOps(repo.Runner);

        await operations.CreateAsync(repo.RepoPath, "from-first", first, TestContext.Current.CancellationToken);

        var branchSha = repo.Run("rev-parse", "from-first").StandardOutput.Trim();
        Assert.Equal(first, branchSha);
    }

    [Fact]
    public async Task IsValidNameAsync_ChecksRefFormat()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var operations = new BranchOps(repo.Runner);

        Assert.True(await operations.IsValidNameAsync(repo.RepoPath, "feature/demo", TestContext.Current.CancellationToken));
        Assert.False(await operations.IsValidNameAsync(repo.RepoPath, "bad..name", TestContext.Current.CancellationToken));
        Assert.False(await operations.IsValidNameAsync(repo.RepoPath, "bad name", TestContext.Current.CancellationToken));
        Assert.False(await operations.IsValidNameAsync(repo.RepoPath, " ", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CreateBranch_InvalidName_ThrowsGitException()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var operations = new BranchOps(repo.Runner);

        await Assert.ThrowsAsync<GitException>(() => operations.CreateAsync(repo.RepoPath, "bad..name", cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TrackAndUntrack_ChangesUpstreamRef()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Run("remote", "add", "origin", "https://example.invalid/repo.git");
        repo.Run("update-ref", "refs/remotes/origin/main", "HEAD");
        var operations = new BranchOps(repo.Runner);

        await operations.TrackAsync(repo.RepoPath, "main", "origin/main", cancellationToken: TestContext.Current.CancellationToken);
        var tracked = await repo.Runner.RunAsync(repo.RepoPath, ["rev-parse", "--abbrev-ref", "main@{u}"], new GitOptions { BackgroundRead = true, ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(0, tracked.ExitCode);
        Assert.Equal("origin/main", tracked.StandardOutput.Trim());

        await operations.UntrackAsync(repo.RepoPath, "main", cancellationToken: TestContext.Current.CancellationToken);
        var untracked = await repo.Runner.RunAsync(repo.RepoPath, ["rev-parse", "--abbrev-ref", "main@{u}"], new GitOptions { BackgroundRead = true, ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, untracked.ExitCode);
    }

    [Fact]
    public async Task CheckoutRemoteAsLocalAsync_CreatesTrackingBranch()
    {
        using var repo = new TempRepo();
        var barePath = Directory.CreateTempSubdirectory("woodpile-branchbare-").FullName;
        try
        {
            await repo.Runner.RunAsync(barePath, ["init", "--bare", "--quiet"], cancellationToken: TestContext.Current.CancellationToken);
            repo.WriteFile("file.txt", "content");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "origin", "main");
            repo.Branch("feature/demo");
            repo.Run("push", "--quiet", "origin", "feature/demo");
            repo.Run("branch", "-D", "feature/demo");
            repo.Run("fetch", "--quiet", "origin");
            var operations = new BranchOps(repo.Runner);

            await operations.CheckoutRemoteAsLocalAsync(repo.RepoPath, "feature-local", "origin/feature/demo", cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal("feature-local", repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim());
            var tracked = await repo.Runner.RunAsync(repo.RepoPath, ["rev-parse", "--abbrev-ref", "feature-local@{u}"], new GitOptions { BackgroundRead = true, ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(0, tracked.ExitCode);
            Assert.Equal("origin/feature/demo", tracked.StandardOutput.Trim());
        }
        finally
        {
            TestDirectory.Delete(barePath);
        }
    }

    [Fact]
    public async Task CheckoutRemoteAsLocalAsync_NoTrack_LeavesNoUpstream()
    {
        using var repo = new TempRepo();
        var barePath = Directory.CreateTempSubdirectory("woodpile-branchbare-").FullName;
        try
        {
            await repo.Runner.RunAsync(barePath, ["init", "--bare", "--quiet"], cancellationToken: TestContext.Current.CancellationToken);
            repo.WriteFile("file.txt", "content");
            repo.Commit("Base commit");
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "origin", "main");
            repo.Branch("feature/demo");
            repo.Run("push", "--quiet", "origin", "feature/demo");
            repo.Run("branch", "-D", "feature/demo");
            repo.Run("fetch", "--quiet", "origin");
            var operations = new BranchOps(repo.Runner);

            await operations.CheckoutRemoteAsLocalAsync(repo.RepoPath, "feature-local", "origin/feature/demo", track: false, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal("feature-local", repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim());
            var tracked = await repo.Runner.RunAsync(repo.RepoPath, ["rev-parse", "--abbrev-ref", "feature-local@{u}"], new GitOptions { BackgroundRead = true, ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
            Assert.NotEqual(0, tracked.ExitCode);
        }
        finally
        {
            TestDirectory.Delete(barePath);
        }
    }

    [Fact]
    public async Task DeleteAsync_UnmergedBranchWithoutForce_ThrowsAndKeepsBranch()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Branch("topic");
        repo.Checkout("topic");
        repo.WriteFile("topic.txt", "topic");
        repo.Commit("Topic commit");
        repo.Checkout("main");
        var operations = new BranchOps(repo.Runner);

        var error = await Assert.ThrowsAsync<GitException>(() => operations.DeleteAsync(repo.RepoPath, "topic", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("not fully merged", error.StandardError, StringComparison.Ordinal);
        Assert.Contains("topic", repo.Run("branch", "--list", "topic").StandardOutput);
    }

    [Fact]
    public async Task DeleteAsync_UnmergedBranchWithForce_DeletesBranch()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Branch("topic");
        repo.Checkout("topic");
        repo.WriteFile("topic.txt", "topic");
        repo.Commit("Topic commit");
        repo.Checkout("main");

        await new BranchOps(repo.Runner).DeleteAsync(repo.RepoPath, "topic", force: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.DoesNotContain("topic", repo.Run("branch", "--list", "topic").StandardOutput);
    }

    [Fact]
    public async Task RenameAndDeleteBranch_WorkOnTempRepo()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Branch("old-name");
        var branches = new BranchOps(repo.Runner);

        await branches.RenameAsync(repo.RepoPath, "old-name", "new-name", cancellationToken: TestContext.Current.CancellationToken);
        var renamed = repo.Run("branch", "--list", "new-name").StandardOutput;
        Assert.Contains("new-name", renamed);

        await branches.DeleteAsync(repo.RepoPath, "new-name", cancellationToken: TestContext.Current.CancellationToken);
        var deleted = repo.Run("branch", "--list", "new-name").StandardOutput;
        Assert.DoesNotContain("new-name", deleted);
    }
}
