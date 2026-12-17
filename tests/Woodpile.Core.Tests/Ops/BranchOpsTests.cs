using Woodpile.Core.Git;
using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class BranchOpsTests
{
    [Fact]
    public async Task CreateAndCheckoutBranch_UpdatesHead()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var operations = new BranchOps(repo.Runner);

        await operations.CreateAsync(repo.RepoPath, "feature/demo");
        await operations.CheckoutAsync(repo.RepoPath, "feature/demo");

        var head = repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim();
        Assert.Equal("feature/demo", head);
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

        await operations.CreateAsync(repo.RepoPath, "from-first", first);

        var branchSha = repo.Run("rev-parse", "from-first").StandardOutput.Trim();
        Assert.Equal(first, branchSha);
    }

    [Fact]
    public async Task CreateBranch_InvalidName_ThrowsGitException()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var operations = new BranchOps(repo.Runner);

        await Assert.ThrowsAsync<GitException>(() => operations.CreateAsync(repo.RepoPath, "bad..name"));
    }
}
