using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class MergeModeTests
{
    private static string Parents(TempRepo repo) =>
        repo.Run("show", "-s", "--format=%P", "HEAD").StandardOutput.Trim();

    [Fact]
    public async Task MergeAsync_Default_FastForwardsWhenPossible()
    {
        using var repo = new TempRepo();
        var tip = MergeSequencerTestHelpers.CreateFeatureCommit(repo, "feature.txt", "feature");

        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(tip, MergeSequencerTestHelpers.Head(repo, "HEAD"));
    }

    [Fact]
    public async Task MergeAsync_NoFastForward_CreatesMergeCommitEvenWhenFastForwardIsPossible()
    {
        using var repo = new TempRepo();
        var tip = MergeSequencerTestHelpers.CreateFeatureCommit(repo, "feature.txt", "feature");

        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", MergeMode.NoFastForward, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(tip, MergeSequencerTestHelpers.Head(repo, "HEAD"));
        Assert.Equal(2, Parents(repo).Split(' ').Length);
    }

    [Fact]
    public async Task MergeAsync_Squash_StagesTheChangesAndDoesNotCommit()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateFeatureCommit(repo, "feature.txt", "feature");
        var before = MergeSequencerTestHelpers.Head(repo, "HEAD");

        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", MergeMode.Squash, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(before, MergeSequencerTestHelpers.Head(repo, "HEAD"));
        Assert.Equal("feature.txt", repo.Run("diff", "--cached", "--name-only").StandardOutput.Trim());
        Assert.Equal(RepoState.Clean, await MergeSequencerTestHelpers.ReadStateAsync(repo));
        Assert.True(File.Exists(Path.Combine(repo.RepoPath, ".git", "SQUASH_MSG")));
    }

    [Fact]
    public async Task MergeAsync_SquashWithConflict_DoesNotThrowAndKeepsUnmergedFiles()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");

        var result = await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", MergeMode.Squash, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, result.ExitCode);
        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(status.Changes, change => change.Status == FileChangeStatus.Unmerged);
    }

    [Fact]
    public async Task AbortAsync_SquashConflict_RestoresCleanTreeAndRemovesTheSquashMessage()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");
        var operations = new MergeOps(repo.Runner);
        await operations.MergeAsync(repo.RepoPath, "feature", MergeMode.Squash, cancellationToken: TestContext.Current.CancellationToken);

        await operations.AbortAsync(repo.RepoPath, RepoState.Clean, cancellationToken: TestContext.Current.CancellationToken);

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(status.Changes);
        Assert.Equal("main", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, ".git", "SQUASH_MSG")));
    }

    [Fact]
    public async Task AbortAsync_StashPopConflict_RefusesAndKeepsTheStagedChange()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "stashed");
        repo.Run("stash");
        repo.WriteFile("file.txt", "committed");
        repo.Commit("Change");
        repo.WriteFile("other.txt", "staged");
        repo.Run("add", "other.txt");
        await repo.Runner.RunAsync(repo.RepoPath, ["stash", "apply"], new Woodpile.Git.Running.GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new MergeOps(repo.Runner).AbortAsync(repo.RepoPath, RepoState.Clean, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("staged", File.ReadAllText(Path.Combine(repo.RepoPath, "other.txt")));
        Assert.Equal("other.txt", repo.Run("diff", "--cached", "--name-only", "--", "other.txt").StandardOutput.Trim());
    }

    [Fact]
    public async Task MergeAsync_SquashRefusedByLocalEdit_Throws()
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

        await Assert.ThrowsAsync<Woodpile.Git.Running.GitException>(() =>
            new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", MergeMode.Squash, cancellationToken: TestContext.Current.CancellationToken));
    }
}
