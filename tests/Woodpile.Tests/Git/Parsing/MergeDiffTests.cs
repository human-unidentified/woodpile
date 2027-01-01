using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class MergeDiffTests
{
    [Fact]
    public async Task MergeCommit_ShowsDiffAgainstFirstParent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.WriteFile("b.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "feature");
        repo.WriteFile("a.txt", "feature\n");
        repo.WriteFile("new.txt", "new\n");
        repo.Commit("Feature");
        repo.Run("switch", "main");
        repo.WriteFile("other.txt", "main\n");
        repo.Commit("Main");
        repo.Run("merge", "--no-ff", "-m", "Merge feature", "feature");

        var mergeSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var firstParent = repo.Run("rev-parse", "HEAD^1").StandardOutput.Trim();
        var parser = new DiffParser(repo.Runner);

        var mergeDiff = await parser.ReadCommitDiffAsync(repo.RepoPath, mergeSha, cancellationToken: TestContext.Current.CancellationToken);
        var firstParentDiff = await parser.ReadComparisonDiffAsync(repo.RepoPath, firstParent, mergeSha, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(firstParentDiff.Select(file => file.NewPath), mergeDiff.Select(file => file.NewPath));
        Assert.Contains(mergeDiff, file => file.NewPath == "a.txt"
            && file.Hunks.SelectMany(hunk => hunk.Lines).Any(line => line.Kind == DiffLineKind.Added && line.Text == "feature"));
        Assert.Contains(mergeDiff, file => file.NewPath == "new.txt" && file.IsNewFile);
        Assert.DoesNotContain(mergeDiff, file => file.NewPath == "other.txt");

        var mergeChanges = await parser.ReadCommitFileChangesAsync(repo.RepoPath, mergeSha, TestContext.Current.CancellationToken);
        var firstParentChanges = await parser.ReadComparisonFileChangesAsync(repo.RepoPath, firstParent, mergeSha, TestContext.Current.CancellationToken);
        Assert.Equal(
            firstParentChanges.Select(change => (change.Path, change.Status)),
            mergeChanges.Select(change => (change.Path, change.Status)));
    }
}
