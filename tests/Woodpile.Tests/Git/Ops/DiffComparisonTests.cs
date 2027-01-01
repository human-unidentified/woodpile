using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class DiffComparisonTests
{
    [Fact]
    public async Task Comparison_ReturnsModifiedAndAddedFilesAndFileDiff()
    {
        using var repo = new TempRepo();
        repo.WriteFile("changed.txt", "one\n");
        repo.WriteFile("same.txt", "same\n");
        repo.Commit("Base");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("changed.txt", "two\nthree\n");
        repo.WriteFile("added.txt", "new file\n");
        repo.Commit("Second");
        var second = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        var changes = await session.ReadComparisonFileChangesAsync(first, second, TestContext.Current.CancellationToken);

        Assert.Equal(2, changes.Count);
        var modified = Assert.Single(changes, change => change.Path == "changed.txt");
        Assert.Equal(FileChangeStatus.Modified, modified.Status);
        var added = Assert.Single(changes, change => change.Path == "added.txt");
        Assert.Equal(FileChangeStatus.Added, added.Status);

        var files = await session.ReadComparisonDiffAsync(first, second, "changed.txt", cancellationToken: TestContext.Current.CancellationToken);
        var diffFile = Assert.Single(files);
        Assert.Equal("changed.txt", diffFile.NewPath);
        var lines = diffFile.Hunks.SelectMany(hunk => hunk.Lines).ToList();
        Assert.Contains(lines, line => line.Kind == DiffLineKind.Added && line.Text == "two");
        Assert.Contains(lines, line => line.Kind == DiffLineKind.Removed && line.Text == "one");
        Assert.DoesNotContain(lines, line => line.Text == "new file");

        Assert.Empty(await session.ReadComparisonFileChangesAsync(second, second, TestContext.Current.CancellationToken));
    }
}
