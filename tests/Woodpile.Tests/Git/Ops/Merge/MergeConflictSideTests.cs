using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class MergeConflictSideTests
{
    // "ours" is main, "theirs" is feature.
    private static async Task<MergeOps> StartDeleteConflictAsync(TempRepo repo, bool deletedByUs)
    {
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.Checkout("feature");
        if (deletedByUs)
        {
            repo.WriteFile("file.txt", "feature edit");
        }
        else
        {
            File.Delete(Path.Combine(repo.RepoPath, "file.txt"));
        }

        repo.Commit("Feature change");
        repo.Checkout("main");
        if (deletedByUs)
        {
            File.Delete(Path.Combine(repo.RepoPath, "file.txt"));
        }
        else
        {
            repo.WriteFile("file.txt", "main edit");
        }

        repo.Commit("Main change");
        var operations = new MergeOps(repo.Runner);
        await operations.MergeAsync(repo.RepoPath, "feature");
        return operations;
    }

    private static string FilePath(TempRepo repo) => Path.Combine(repo.RepoPath, "file.txt");

    private static async Task AssertNoConflictsAsync(TempRepo repo)
    {
        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.DoesNotContain(status.Changes, change => change.Status == FileChangeStatus.Unmerged);
    }

    [Fact]
    public async Task ReadConflictSides_ModifiedByBoth_HasBothSides()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");
        var operations = new MergeOps(repo.Runner);
        await operations.MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);

        var sides = await operations.ReadConflictSidesAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        Assert.Equal(new ConflictSides(true, true), sides);
    }

    [Fact]
    public async Task ReadConflictSides_DeletedByThem_HasOnlyOurs()
    {
        using var repo = new TempRepo();
        var operations = await StartDeleteConflictAsync(repo, deletedByUs: false);

        Assert.Equal(new ConflictSides(true, false), await operations.ReadConflictSidesAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadConflictSides_DeletedByUs_HasOnlyTheirs()
    {
        using var repo = new TempRepo();
        var operations = await StartDeleteConflictAsync(repo, deletedByUs: true);

        Assert.Equal(new ConflictSides(false, true), await operations.ReadConflictSidesAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TakeOurs_DeletedByThem_KeepsOurFile()
    {
        using var repo = new TempRepo();
        var operations = await StartDeleteConflictAsync(repo, deletedByUs: false);

        await operations.TakeOursAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        Assert.Equal("main edit", File.ReadAllText(FilePath(repo)));
        await AssertNoConflictsAsync(repo);
        await operations.ContinueAsync(repo.RepoPath, RepoState.Merging, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(RepoState.Clean, await MergeSequencerTestHelpers.ReadStateAsync(repo));
    }

    [Fact]
    public async Task TakeTheirs_DeletedByThem_DeletesTheFile()
    {
        using var repo = new TempRepo();
        var operations = await StartDeleteConflictAsync(repo, deletedByUs: false);

        await operations.TakeTheirsAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        Assert.False(File.Exists(FilePath(repo)));
        await AssertNoConflictsAsync(repo);
        await operations.ContinueAsync(repo.RepoPath, RepoState.Merging, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(RepoState.Clean, await MergeSequencerTestHelpers.ReadStateAsync(repo));
    }

    [Fact]
    public async Task TakeOurs_DeletedByUs_DeletesTheFile()
    {
        using var repo = new TempRepo();
        var operations = await StartDeleteConflictAsync(repo, deletedByUs: true);

        await operations.TakeOursAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        Assert.False(File.Exists(FilePath(repo)));
        await AssertNoConflictsAsync(repo);
        await operations.ContinueAsync(repo.RepoPath, RepoState.Merging, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(RepoState.Clean, await MergeSequencerTestHelpers.ReadStateAsync(repo));
    }

    [Fact]
    public async Task TakeTheirs_DeletedByUs_KeepsTheirFile()
    {
        using var repo = new TempRepo();
        var operations = await StartDeleteConflictAsync(repo, deletedByUs: true);

        await operations.TakeTheirsAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);

        Assert.Equal("feature edit", File.ReadAllText(FilePath(repo)));
        await AssertNoConflictsAsync(repo);
        await operations.ContinueAsync(repo.RepoPath, RepoState.Merging, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(RepoState.Clean, await MergeSequencerTestHelpers.ReadStateAsync(repo));
    }
}
