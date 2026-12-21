using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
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

        await new MergeOps(repo.Runner).RevertAsync(repo.RepoPath, Head(repo, "HEAD"));

        Assert.Equal("Revert \"Add file\"", repo.Run("log", "-1", "--format=%s").StandardOutput.Trim());
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "added.txt")));
        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
    }

    [Fact]
    public async Task RevertAsync_WithConflict_ThrowsAndLeavesRevertingState()
    {
        using var repo = new TempRepo();
        var target = CreateRevertConflict(repo);

        await Assert.ThrowsAsync<GitException>(() => new MergeOps(repo.Runner).RevertAsync(repo.RepoPath, target));

        Assert.Equal(RepoState.Reverting, await ReadStateAsync(repo));
    }

    [Fact]
    public async Task RevertConflict_AbortRestoresHead()
    {
        using var repo = new TempRepo();
        var target = CreateRevertConflict(repo);
        var headBefore = Head(repo, "HEAD");
        var operations = new MergeOps(repo.Runner);
        await Assert.ThrowsAsync<GitException>(() => operations.RevertAsync(repo.RepoPath, target));

        await operations.AbortAsync(repo.RepoPath, RepoState.Reverting);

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
        await Assert.ThrowsAsync<GitException>(() => operations.RevertAsync(repo.RepoPath, target));

        repo.WriteFile("file.txt", "resolved");
        await operations.MarkResolvedAsync(repo.RepoPath, "file.txt");
        await operations.ContinueAsync(repo.RepoPath, RepoState.Reverting);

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
        await Assert.ThrowsAsync<GitException>(() => operations.RevertAsync(repo.RepoPath, target));
        await operations.TakeOursAsync(repo.RepoPath, "file.txt");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.ContinueAsync(repo.RepoPath, RepoState.Reverting));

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
        await Assert.ThrowsAsync<GitException>(() => operations.RevertAsync(repo.RepoPath, target));
        await operations.TakeOursAsync(repo.RepoPath, "file.txt");

        await operations.SkipAsync(repo.RepoPath, RepoState.Reverting);

        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
        Assert.Equal(headBefore, Head(repo, "HEAD"));
        Assert.Equal("second", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }
}
