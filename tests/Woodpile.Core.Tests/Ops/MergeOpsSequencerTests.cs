using Woodpile.Core.Git;
using Woodpile.Core.Model;
using Woodpile.Core.Ops;
using Woodpile.Core.Parsing;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class MergeOpsSequencerTests
{
    [Fact]
    public async Task CherryPickAsync_AppliesCommitOnTopOfHead()
    {
        using var repo = new TempRepo();
        var featureTip = CreateFeatureCommit(repo, "feature.txt", "feature");
        repo.WriteFile("main.txt", "main");
        repo.Commit("Main change");

        await new MergeOps(repo.Runner).CherryPickAsync(repo.RepoPath, featureTip);

        Assert.Equal("Feature change", repo.Run("log", "-1", "--format=%s").StandardOutput.Trim());
        Assert.NotEqual(featureTip, Head(repo, "HEAD"));
        Assert.Equal("feature", File.ReadAllText(Path.Combine(repo.RepoPath, "feature.txt")));
        Assert.Equal("main", repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim());
        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
    }

    [Fact]
    public async Task CherryPickAsync_WithConflict_ThrowsAndLeavesCherryPickingState()
    {
        using var repo = new TempRepo();
        var tip = CreateConflictingCommit(repo, "feature");

        await Assert.ThrowsAsync<GitException>(() => new MergeOps(repo.Runner).CherryPickAsync(repo.RepoPath, tip));

        Assert.Equal(RepoState.CherryPicking, await ReadStateAsync(repo));
        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.Contains(status.Changes, change => change.Path == "file.txt" && change.Status == FileChangeStatus.Unmerged);
    }

    [Fact]
    public async Task CherryPickConflict_AbortRestoresHead()
    {
        using var repo = new TempRepo();
        var tip = CreateConflictingCommit(repo, "feature");
        var mainHead = Head(repo, "HEAD");
        var operations = new MergeOps(repo.Runner);
        await Assert.ThrowsAsync<GitException>(() => operations.CherryPickAsync(repo.RepoPath, tip));

        await operations.AbortAsync(repo.RepoPath, RepoState.CherryPicking);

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
        await Assert.ThrowsAsync<GitException>(() => operations.CherryPickAsync(repo.RepoPath, tip));

        await operations.TakeTheirsAsync(repo.RepoPath, "file.txt");
        await operations.ContinueAsync(repo.RepoPath, RepoState.CherryPicking);

        Assert.Equal(RepoState.Clean, await ReadStateAsync(repo));
        Assert.Equal(mainHead, Head(repo, "HEAD~1"));
        Assert.Equal("Feature change", repo.Run("log", "-1", "--format=%s").StandardOutput.Trim());
        Assert.Equal("feature", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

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

    [Fact]
    public async Task TakeTheirsAsync_InMergeConflict_UsesIncomingVersionAndStagesIt()
    {
        using var repo = new TempRepo();
        CreateConflictingCommit(repo, "feature");
        var operations = new MergeOps(repo.Runner);
        await operations.MergeAsync(repo.RepoPath, "feature");

        await operations.TakeTheirsAsync(repo.RepoPath, "file.txt");

        Assert.Equal("feature", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.DoesNotContain(status.Changes, change => change.Status == FileChangeStatus.Unmerged);
        await operations.ContinueAsync(repo.RepoPath, RepoState.Merging);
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

        await new MergeOps(repo.Runner).CheckoutDetachedAsync(repo.RepoPath, first);

        Assert.Equal(first, Head(repo, "HEAD"));
        var symbolic = await repo.Runner.RunAsync(
            repo.RepoPath,
            ["symbolic-ref", "-q", "HEAD"],
            new GitOptions { ThrowOnError = false });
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
            new MergeOps(repo.Runner).CheckoutDetachedAsync(repo.RepoPath, "0123456789abcdef0123456789abcdef01234567"));
    }

    private static string CreateFeatureCommit(TempRepo repo, string file, string content)
    {
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.Checkout("feature");
        repo.WriteFile(file, content);
        repo.Commit("Feature change");
        var tip = Head(repo, "HEAD");
        repo.Checkout("main");
        return tip;
    }

    // Leaves main with "main" in file.txt. The returned commit on "feature" sets file.txt to "feature".
    private static string CreateConflictingCommit(TempRepo repo, string branch)
    {
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch(branch);
        repo.Checkout(branch);
        repo.WriteFile("file.txt", "feature");
        repo.Commit("Feature change");
        var tip = Head(repo, "HEAD");
        repo.Checkout("main");
        repo.WriteFile("file.txt", "main");
        repo.Commit("Main change");
        return tip;
    }

    // HEAD has "second" in file.txt. Reverting the returned commit ("first") conflicts.
    private static string CreateRevertConflict(TempRepo repo)
    {
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "first");
        repo.Commit("First change");
        var target = Head(repo, "HEAD");
        repo.WriteFile("file.txt", "second");
        repo.Commit("Second change");
        return target;
    }

    private static Task<RepoState> ReadStateAsync(TempRepo repo) =>
        new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath);

    private static string Head(TempRepo repo, string reference) =>
        repo.Run("rev-parse", reference).StandardOutput.Trim();
}
