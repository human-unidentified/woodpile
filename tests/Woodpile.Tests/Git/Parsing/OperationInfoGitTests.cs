using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class OperationInfoGitTests
{
    [Fact]
    public async Task ReadStatus_CleanRepository_HasNoOperation()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(status.Operation);
    }

    [Fact]
    public async Task ReadStatus_MergeWithConflict_NamesTheMergedBranch()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");
        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Merging, status.State);
        Assert.Equal(new OperationInfo("feature", null, 0, 0), status.Operation);
    }

    [Fact]
    public async Task ReadStatus_RebaseWithConflict_HasBranchBaseAndStep()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");
        repo.Checkout("feature");
        await new MergeOps(repo.Runner).RebaseAsync(repo.RepoPath, "main", cancellationToken: TestContext.Current.CancellationToken);

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Rebasing, status.State);
        Assert.Equal(new OperationInfo("feature", "main", 1, 1), status.Operation);
    }

    [Fact]
    public async Task ReadStatus_CherryPickWithConflict_HasShortCommitId()
    {
        using var repo = new TempRepo();
        var tip = MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");
        await new MergeOps(repo.Runner).CherryPickAsync(repo.RepoPath, tip, cancellationToken: TestContext.Current.CancellationToken);

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.CherryPicking, status.State);
        Assert.Equal(tip[..7], status.Operation?.Source);
    }
}
