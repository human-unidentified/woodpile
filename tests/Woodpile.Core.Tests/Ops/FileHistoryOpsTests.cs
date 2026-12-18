using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class FileHistoryOpsTests
{
    [Fact]
    public async Task ReadHistoryAndDiffs_ReturnFileCommitsAndChanges()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.WriteFile("other.txt", "other\n");
        repo.Commit("First");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var second = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("other.txt", "changed\n");
        repo.Commit("Third");
        var operations = new FileHistoryOps(repo.Runner);

        var history = new List<Woodpile.Core.Model.Commit>();
        await foreach (var commit in operations.ReadHistoryAsync(repo.RepoPath, "file.txt"))
        {
            history.Add(commit);
        }

        Assert.Equal(["Second", "First"], history.Select(commit => commit.Subject).ToArray());

        var commitDiff = await operations.ReadCommitDiffAsync(repo.RepoPath, second, "file.txt");
        Assert.Equal("file.txt", Assert.Single(commitDiff).NewPath);

        var comparisonDiff = await operations.ReadComparisonDiffAsync(repo.RepoPath, first, second, "file.txt");
        var diffFile = Assert.Single(comparisonDiff);
        Assert.Contains(diffFile.Hunks.SelectMany(hunk => hunk.Lines), line => line.Text == "two");
    }

    [Fact]
    public async Task ReadHistoryAsync_FollowsRenamedFile()
    {
        using var repo = new TempRepo();
        repo.WriteFile("old.txt", "one\ntwo\nthree\nfour\nfive\n");
        repo.Commit("Add old");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("mv", "old.txt", "new.txt");
        repo.WriteFile("new.txt", "one\ntwo\nthree\nfour\nchanged\n");
        repo.Commit("Rename and edit");
        var operations = new FileHistoryOps(repo.Runner);

        var shas = new List<string>();
        await foreach (var commit in operations.ReadHistoryAsync(repo.RepoPath, "new.txt"))
        {
            shas.Add(commit.Sha);
        }

        Assert.Equal(2, shas.Count);
        Assert.Contains(first, shas);
    }
}
