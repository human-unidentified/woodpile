using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.MergeSequencerTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class MergeOpsRevertTests
{
    [Fact]
    public async Task RevertAsync_CreatesRevertCommitThatUndoesChange()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("added.txt", "added");
        repo.Commit("Add file");

        await new MergeOps(repo.Runner).RevertAsync(repo.RepoPath, Head(repo, "HEAD"), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("Revert \"Add file\"", repo.Run("log", "-1", "--format=%s").StandardOutput.Trim());
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "added.txt")));
        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
    }

    [Fact]
    public async Task RevertAsync_WithConflict_LeavesRevertingStateWithoutError()
    {
        using var repo = new TempRepo();
        var target = CreateRevertConflict(repo);

        await new MergeOps(repo.Runner).RevertAsync(repo.RepoPath, target, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Reverting, await ReadStateAsync(repo));
    }

    [Fact]
    public async Task RevertConflict_AbortRestoresHead()
    {
        using var repo = new TempRepo();
        var target = CreateRevertConflict(repo);
        var headBefore = Head(repo, "HEAD");
        var operations = new MergeOps(repo.Runner);
        await operations.RevertAsync(repo.RepoPath, target, cancellationToken: TestContext.Current.CancellationToken);

        await operations.AbortAsync(repo.RepoPath, RepoState.Reverting, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
        Assert.Equal(headBefore, Head(repo, "HEAD"));
    }

    [Fact]
    public async Task RevertConflict_ResolveByHandAndContinue_CreatesRevertCommit()
    {
        using var repo = new TempRepo();
        var target = CreateRevertConflict(repo);
        var headBefore = Head(repo, "HEAD");
        var operations = new MergeOps(repo.Runner);
        await operations.RevertAsync(repo.RepoPath, target, cancellationToken: TestContext.Current.CancellationToken);

        repo.WriteFile("file.txt", "resolved");
        await operations.MarkResolvedAsync(repo.RepoPath, "file.txt", cancellationToken: TestContext.Current.CancellationToken);
        await operations.ContinueAsync(repo.RepoPath, RepoState.Reverting, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
        Assert.Equal(headBefore, Head(repo, "HEAD~1"));
        Assert.StartsWith("Revert ", repo.Run("log", "-1", "--format=%s").StandardOutput.Trim());
        Assert.Equal("resolved", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task RevertConflict_TakeOursAndContinue_ReportsEmptyRevertAndKeepsState()
    {
        using var repo = new TempRepo();
        var target = CreateRevertConflict(repo);
        var operations = new MergeOps(repo.Runner);
        await operations.RevertAsync(repo.RepoPath, target, cancellationToken: TestContext.Current.CancellationToken);
        await operations.TakeOursAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.ContinueAsync(repo.RepoPath, RepoState.Reverting, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("Skip", exception.Message);
        Assert.Equal(RepoState.Reverting, await ReadStateAsync(repo));
    }

    [Fact]
    public async Task RevertConflict_TakeOursAndSkip_DropsRevertAndKeepsHead()
    {
        using var repo = new TempRepo();
        var target = CreateRevertConflict(repo);
        var headBefore = Head(repo, "HEAD");
        var operations = new MergeOps(repo.Runner);
        await operations.RevertAsync(repo.RepoPath, target, cancellationToken: TestContext.Current.CancellationToken);
        await operations.TakeOursAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        await operations.SkipAsync(repo.RepoPath, RepoState.Reverting, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
        Assert.Equal(headBefore, Head(repo, "HEAD"));
        Assert.Equal("second", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }
}
