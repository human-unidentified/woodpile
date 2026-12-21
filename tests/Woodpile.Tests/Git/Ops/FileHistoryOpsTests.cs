using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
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

        var history = new List<FileHistoryCommit>();
        await foreach (var commit in operations.ReadHistoryAsync(repo.RepoPath, "file.txt"))
        {
            history.Add(commit);
        }

        Assert.Equal(["Second", "First"], history.Select(commit => commit.Commit.Subject).ToArray());

        var commitDiff = await operations.ReadCommitDiffAsync(repo.RepoPath, second, "file.txt");
        Assert.Equal("file.txt", Assert.Single(commitDiff).NewPath);

        var comparisonDiff = await operations.ReadComparisonDiffAsync(repo.RepoPath, first, second, "file.txt");
        var diffFile = Assert.Single(comparisonDiff);
        Assert.Contains(diffFile.Hunks.SelectMany(hunk => hunk.Lines), line => line.Text == "two");
    }

    [Fact]
    public async Task ReadCommitDiffAsync_PreRenameCommit_UsesOldPath()
    {
        using var repo = new TempRepo();
        repo.WriteFile("old.txt", "one\ntwo\nthree\nfour\nfive\n");
        repo.Commit("Add old");
        repo.Run("mv", "old.txt", "new.txt");
        repo.WriteFile("new.txt", "one\ntwo\nthree\nfour\nchanged\n");
        repo.Commit("Rename and edit");
        var operations = new FileHistoryOps(repo.Runner);

        var history = new List<FileHistoryCommit>();
        await foreach (var commit in operations.ReadHistoryAsync(repo.RepoPath, "new.txt"))
        {
            history.Add(commit);
        }

        Assert.Equal(2, history.Count);
        Assert.Equal("new.txt", history[0].Path);
        var oldCommit = history[1];
        Assert.Equal("old.txt", oldCommit.Path);
        var diff = await operations.ReadCommitDiffAsync(repo.RepoPath, oldCommit.Commit.Sha, oldCommit.Path);

        var file = Assert.Single(diff);
        Assert.Equal("old.txt", file.NewPath);
        Assert.Contains(file.Hunks.SelectMany(hunk => hunk.Lines), line => line.Text == "one");
    }

    [Fact]
    public async Task ReadCommitDiffAsync_PureRenameWithOldPath_HasNoHunks()
    {
        using var repo = new TempRepo();
        repo.WriteFile("old file.txt", "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        repo.Commit("Add old");
        repo.Run("mv", "old file.txt", "new file.txt");
        repo.Commit("Rename only");
        var operations = new FileHistoryOps(repo.Runner);

        var history = new List<FileHistoryCommit>();
        await foreach (var commit in operations.ReadHistoryAsync(repo.RepoPath, "new file.txt"))
        {
            history.Add(commit);
        }

        Assert.Equal(2, history.Count);
        var renameCommit = history[0];
        Assert.Equal("new file.txt", renameCommit.Path);
        Assert.Equal("old file.txt", renameCommit.OldPath);

        var diff = await operations.ReadCommitDiffAsync(repo.RepoPath, renameCommit.Commit.Sha, renameCommit.Path, renameCommit.OldPath);
        var file = Assert.Single(diff);
        Assert.True(file.IsRenamed);
        Assert.Equal("old file.txt", file.OldPath);
        Assert.Equal("new file.txt", file.NewPath);
        Assert.Empty(file.Hunks);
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
            shas.Add(commit.Commit.Sha);
        }

        Assert.Equal(2, shas.Count);
        Assert.Contains(first, shas);
    }
}
