using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class MergePendingMessageTests
{
    private static string GitDir(TempRepo repo) => Path.Combine(repo.RepoPath, ".git");

    private static async Task<MergeOps> StartConflictAsync(TempRepo repo)
    {
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");
        var operations = new MergeOps(repo.Runner);
        await operations.MergeAsync(repo.RepoPath, "feature");
        File.WriteAllText(Path.Combine(repo.RepoPath, "file.txt"), "resolved");
        await operations.MarkResolvedAsync(repo.RepoPath, "file.txt");
        return operations;
    }

    [Fact]
    public async Task ReadPendingMessageAsync_NoMerge_ReturnsNull()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");

        Assert.Null(await MergeOps.ReadPendingMessageAsync(GitDir(repo), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadPendingMessageAsync_MergeWithConflict_ReturnsTheMessageWithoutCommentLines()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");
        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);

        var message = await MergeOps.ReadPendingMessageAsync(GitDir(repo), TestContext.Current.CancellationToken);

        Assert.Equal("Merge branch 'feature'", message);
    }

    [Fact]
    public async Task ReadPendingMessageAsync_AfterSquash_ReturnsTheSquashMessage()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateFeatureCommit(repo, "feature.txt", "feature");
        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", MergeMode.Squash, cancellationToken: TestContext.Current.CancellationToken);

        var message = await MergeOps.ReadPendingMessageAsync(GitDir(repo), TestContext.Current.CancellationToken);

        Assert.StartsWith("Squashed commit of the following:", message);
        Assert.Contains("Feature change", message);
    }

    [Fact]
    public async Task ReadPendingMessageAsync_AfterTheCommit_ReturnsNull()
    {
        using var repo = new TempRepo();
        var operations = await StartConflictAsync(repo);

        await operations.ContinueAsync(repo.RepoPath, RepoState.Merging, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(await MergeOps.ReadPendingMessageAsync(GitDir(repo), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ContinueAsync_WithEditedMessage_CommitsThatMessage()
    {
        using var repo = new TempRepo();
        var operations = await StartConflictAsync(repo);

        await operations.ContinueAsync(repo.RepoPath, RepoState.Merging, message: "Merge feature, keep both lines\n\nSecond paragraph.", cancellationToken: TestContext.Current.CancellationToken);

        var log = repo.Run("log", "-1", "--format=%B").StandardOutput.Trim();
        Assert.Equal("Merge feature, keep both lines\n\nSecond paragraph.", log.Replace("\r\n", "\n"));
        Assert.Equal(2, repo.Run("show", "-s", "--format=%P", "HEAD").StandardOutput.Trim().Split(' ').Length);
        Assert.Equal(RepoState.Clean, await MergeSequencerTestHelpers.ReadStateAsync(repo));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task ContinueAsync_WithoutMessage_UsesTheMessageThatGitPrepared(string? message)
    {
        using var repo = new TempRepo();
        var operations = await StartConflictAsync(repo);

        await operations.ContinueAsync(repo.RepoPath, RepoState.Merging, message: message, cancellationToken: TestContext.Current.CancellationToken);

        Assert.StartsWith("Merge branch 'feature'", repo.Run("log", "-1", "--format=%s").StandardOutput.Trim());
    }
}
