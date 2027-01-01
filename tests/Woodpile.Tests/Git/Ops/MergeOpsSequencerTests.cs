using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.MergeSequencerTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class MergeOpsSequencerTests
{
    [Fact]
    public async Task CherryPickAsync_AppliesCommitOnTopOfHead()
    {
        using var repo = new TempRepo();
        var featureTip = CreateFeatureCommit(repo, "feature.txt", "feature");
        repo.WriteFile("main.txt", "main");
        repo.Commit("Main change");

        await new MergeOps(repo.Runner).CherryPickAsync(repo.RepoPath, featureTip, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("Feature change", repo.Run("log", "-1", "--format=%s").StandardOutput.Trim());
        Assert.NotEqual(featureTip, Head(repo, "HEAD"));
        Assert.Equal("feature", File.ReadAllText(Path.Combine(repo.RepoPath, "feature.txt")));
        Assert.Equal("main", repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim());
        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
    }

    [Fact]
    public async Task CherryPickAsync_WithConflict_LeavesCherryPickingStateWithoutError()
    {
        using var repo = new TempRepo();
        var tip = CreateConflictingCommit(repo, "feature");

        await new MergeOps(repo.Runner).CherryPickAsync(repo.RepoPath, tip, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.CherryPicking, await ReadStateAsync(repo));
        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(status.Changes, change => change.Path == "file.txt" && change.Status == FileChangeStatus.Unmerged);
    }

    [Fact]
    public async Task CherryPickAsync_WouldOverwriteLocalChange_ThrowsAndStaysClean()
    {
        using var repo = new TempRepo();
        var tip = CreateFeatureCommit(repo, "file.txt", "feature");
        repo.WriteFile("file.txt", "local edit");

        await Assert.ThrowsAsync<GitException>(() => new MergeOps(repo.Runner).CherryPickAsync(repo.RepoPath, tip, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
        Assert.Equal("local edit", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task CherryPickConflict_AbortRestoresHead()
    {
        using var repo = new TempRepo();
        var tip = CreateConflictingCommit(repo, "feature");
        var mainHead = Head(repo, "HEAD");
        var operations = new MergeOps(repo.Runner);
        await operations.CherryPickAsync(repo.RepoPath, tip, cancellationToken: TestContext.Current.CancellationToken);

        await operations.AbortAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
        Assert.Equal(mainHead, Head(repo, "HEAD"));
        Assert.Equal("main", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task CherryPickConflict_TakeTheirsAndContinue_CreatesCommit()
    {
        using var repo = new TempRepo();
        var tip = CreateConflictingCommit(repo, "feature");
        var mainHead = Head(repo, "HEAD");
        var operations = new MergeOps(repo.Runner);
        await operations.CherryPickAsync(repo.RepoPath, tip, cancellationToken: TestContext.Current.CancellationToken);

        await operations.TakeTheirsAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);
        await operations.ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
        Assert.Equal(mainHead, Head(repo, "HEAD~1"));
        Assert.Equal("Feature change", repo.Run("log", "-1", "--format=%s").StandardOutput.Trim());
        Assert.Equal("feature", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }


    [Fact]
    public async Task CherryPickConflict_TakeOursAndContinue_ReportsEmptyCherryPickAndKeepsState()
    {
        using var repo = new TempRepo();
        var tip = CreateConflictingCommit(repo, "feature");
        var operations = new MergeOps(repo.Runner);
        await operations.CherryPickAsync(repo.RepoPath, tip, cancellationToken: TestContext.Current.CancellationToken);
        await operations.TakeOursAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("Skip", exception.Message);
        Assert.Equal(RepoState.CherryPicking, await ReadStateAsync(repo));
    }

    [Fact]
    public async Task CherryPickConflict_TakeOursAndSkip_DropsCherryPickAndKeepsHead()
    {
        using var repo = new TempRepo();
        var tip = CreateConflictingCommit(repo, "feature");
        var headBefore = Head(repo, "HEAD");
        var operations = new MergeOps(repo.Runner);
        await operations.CherryPickAsync(repo.RepoPath, tip, cancellationToken: TestContext.Current.CancellationToken);
        await operations.TakeOursAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        await operations.SkipAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
        Assert.Equal(headBefore, Head(repo, "HEAD"));
    }
    [Fact]
    public async Task TakeTheirsAsync_InMergeConflict_UsesIncomingVersionAndStagesIt()
    {
        using var repo = new TempRepo();
        CreateConflictingCommit(repo, "feature");
        var operations = new MergeOps(repo.Runner);
        await operations.MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);

        await operations.TakeTheirsAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        Assert.Equal("feature", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.DoesNotContain(status.Changes, change => change.Status == FileChangeStatus.Unmerged);
        await operations.ContinueAsync(repo.RepoPath, RepoState.Merging, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
    }

    [Fact]
    public async Task CheckoutDetachedAsync_DetachesHeadAtCommit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First");
        var first = Head(repo, "HEAD");
        repo.WriteFile("file.txt", "two");
        repo.Commit("Second");

        await new MergeOps(repo.Runner).CheckoutDetachedAsync(repo.RepoPath, first, TestContext.Current.CancellationToken);

        Assert.Equal(first, Head(repo, "HEAD"));
        var symbolic = await repo.Runner.RunAsync(repo.RepoPath, ["symbolic-ref", "-q", "HEAD"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, symbolic.ExitCode);
        Assert.Equal("one", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task CheckoutDetachedAsync_WithUnknownCommit_ThrowsGitException()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First");

        await Assert.ThrowsAsync<GitException>(() =>
            new MergeOps(repo.Runner).CheckoutDetachedAsync(repo.RepoPath, "0123456789abcdef0123456789abcdef01234567", TestContext.Current.CancellationToken));
    }
}
