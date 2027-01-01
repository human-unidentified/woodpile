using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class MergeUnresolveTests
{
    private static async Task<bool> HasConflictAsync(TempRepo repo)
    {
        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        return status.Changes.Any(change => change.Status == FileChangeStatus.Unmerged);
    }

    [Fact]
    public async Task MarkUnresolved_AfterMarkResolved_ConflictIsBackAndFileIsKept()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");
        var operations = new MergeOps(repo.Runner);
        await operations.MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);
        repo.WriteFile("file.txt", "my merged text");
        await operations.MarkResolvedAsync(repo.RepoPath, "file.txt", cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(await HasConflictAsync(repo));

        await operations.MarkUnresolvedAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        Assert.True(await HasConflictAsync(repo));
        Assert.Equal("my merged text", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task MarkUnresolved_AfterTakeTheirs_ConflictIsBack()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");
        var operations = new MergeOps(repo.Runner);
        await operations.MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);
        await operations.TakeTheirsAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        await operations.MarkUnresolvedAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        Assert.True(await HasConflictAsync(repo));
    }
}
