using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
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
        await foreach (var commit in operations.ReadHistoryAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken))
        {
            history.Add(commit);
        }

        Assert.Equal(["Second", "First"], history.Select(commit => commit.Commit.Subject).ToArray());

        var commitDiff = await operations.ReadCommitDiffAsync(repo.RepoPath, second, "file.txt", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("file.txt", Assert.Single(commitDiff).NewPath);

        var comparisonDiff = await operations.ReadComparisonDiffAsync(repo.RepoPath, first, second, "file.txt", cancellationToken: TestContext.Current.CancellationToken);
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
        await foreach (var commit in operations.ReadHistoryAsync(repo.RepoPath, "new.txt", TestContext.Current.CancellationToken))
        {
            history.Add(commit);
        }

        Assert.Equal(2, history.Count);
        Assert.Equal("new.txt", history[0].Path);
        var oldCommit = history[1];
        Assert.Equal("old.txt", oldCommit.Path);
        var diff = await operations.ReadCommitDiffAsync(repo.RepoPath, oldCommit.Commit.Sha, oldCommit.Path, cancellationToken: TestContext.Current.CancellationToken);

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
        await foreach (var commit in operations.ReadHistoryAsync(repo.RepoPath, "new file.txt", TestContext.Current.CancellationToken))
        {
            history.Add(commit);
        }

        Assert.Equal(2, history.Count);
        var renameCommit = history[0];
        Assert.Equal("new file.txt", renameCommit.Path);
        Assert.Equal("old file.txt", renameCommit.OldPath);

        var diff = await operations.ReadCommitDiffAsync(repo.RepoPath, renameCommit.Commit.Sha, renameCommit.Path, renameCommit.OldPath, cancellationToken: TestContext.Current.CancellationToken);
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
        await foreach (var commit in operations.ReadHistoryAsync(repo.RepoPath, "new.txt", TestContext.Current.CancellationToken))
        {
            shas.Add(commit.Commit.Sha);
        }

        Assert.Equal(2, shas.Count);
        Assert.Contains(first, shas);
    }

    private static async Task<List<FileHistoryCommit>> ReadAsync(FileHistoryOps operations, string repoPath, PathHistoryQuery query)
    {
        var history = new List<FileHistoryCommit>();
        await foreach (var commit in operations.ReadHistoryAsync(repoPath, query))
        {
            history.Add(commit);
        }

        return history;
    }

    [Fact]
    public async Task ReadHistoryAsync_FolderWithRenameInside_ListsEveryCommitOfTheFolder()
    {
        using var repo = new TempRepo();
        repo.WriteFile("dir/old.txt", "one\ntwo\nthree\nfour\nfive\n");
        repo.WriteFile("other.txt", "other\n");
        repo.Commit("Add old");
        repo.Run("mv", "dir/old.txt", "dir/new.txt");
        repo.Commit("Rename inside");
        repo.WriteFile("other.txt", "changed\n");
        repo.Commit("Touch other");
        repo.WriteFile("dir/new.txt", "one\ntwo\nthree\nfour\nsix\n");
        repo.Commit("Edit new");
        var operations = new FileHistoryOps(repo.Runner);

        var history = await ReadAsync(operations, repo.RepoPath, new PathHistoryQuery("HEAD", "dir", IsFolder: true));

        Assert.Equal(["Edit new", "Rename inside", "Add old"], history.Select(commit => commit.Commit.Subject).ToArray());
        Assert.All(history, commit =>
        {
            Assert.Equal("dir", commit.Path);
            Assert.Null(commit.OldPath);
        });
        var diff = await operations.ReadCommitDiffAsync(repo.RepoPath, history[1].Commit.Sha, "dir", cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEmpty(diff);
    }

    [Fact]
    public async Task ReadHistoryAsync_MergeWithSideBranchChange_DiffersByFirstParent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("dir/a.txt", "base\n");
        repo.WriteFile("other.txt", "base\n");
        repo.Commit("Base");
        var main = repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim();
        repo.Run("checkout", "--quiet", "-b", "side");
        repo.WriteFile("dir/a.txt", "side\n");
        repo.Commit("Side change");
        repo.Checkout(main);
        repo.WriteFile("other.txt", "main\n");
        repo.Commit("Main change");
        repo.Run("merge", "--no-ff", "--quiet", "-m", "Merge side", "side");
        var operations = new FileHistoryOps(repo.Runner);

        var full = await ReadAsync(operations, repo.RepoPath, new PathHistoryQuery("HEAD", "dir", IsFolder: true));
        var firstParent = await ReadAsync(operations, repo.RepoPath, new PathHistoryQuery("HEAD", "dir", IsFolder: true, FirstParent: true));

        Assert.Equal(["Side change", "Base"], full.Select(commit => commit.Commit.Subject).ToArray());
        Assert.Equal(["Merge side", "Base"], firstParent.Select(commit => commit.Commit.Subject).ToArray());
    }

    [Fact]
    public async Task ReadHistoryAsync_FileFollowFlag_ControlsRenameTracking()
    {
        using var repo = new TempRepo();
        repo.WriteFile("old.txt", "one\ntwo\nthree\nfour\nfive\n");
        repo.Commit("Add old");
        repo.Run("mv", "old.txt", "new.txt");
        repo.Commit("Rename");
        var operations = new FileHistoryOps(repo.Runner);

        var followed = await ReadAsync(operations, repo.RepoPath, new PathHistoryQuery("HEAD", "new.txt", IsFolder: false));
        var notFollowed = await ReadAsync(operations, repo.RepoPath, new PathHistoryQuery("HEAD", "new.txt", IsFolder: false, Follow: false));

        Assert.Equal(["Rename", "Add old"], followed.Select(commit => commit.Commit.Subject).ToArray());
        Assert.Equal("old.txt", followed[0].OldPath);
        var single = Assert.Single(notFollowed);
        Assert.Equal("Rename", single.Commit.Subject);
        Assert.Equal("new.txt", single.Path);
        Assert.Null(single.OldPath);
    }

    [Fact]
    public async Task ReadHistoryAsync_RevisionOtherThanHead_StartsAtThatRevision()
    {
        using var repo = new TempRepo();
        repo.WriteFile("dir/a.txt", "one\n");
        repo.Commit("First");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("dir/a.txt", "two\n");
        repo.Commit("Second");
        var operations = new FileHistoryOps(repo.Runner);

        var folder = await ReadAsync(operations, repo.RepoPath, new PathHistoryQuery(first, "dir", IsFolder: true));
        var file = await ReadAsync(operations, repo.RepoPath, new PathHistoryQuery(first, "dir/a.txt", IsFolder: false));

        Assert.Equal("First", Assert.Single(folder).Commit.Subject);
        Assert.Equal("First", Assert.Single(file).Commit.Subject);
    }

    [Fact]
    public async Task ReadBoundedDiffs_CommitComparisonRenameAndRoot()
    {
        using var repo = new TempRepo();
        repo.WriteFile("old.txt", "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        repo.Commit("Add old");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("mv", "old.txt", "new.txt");
        repo.WriteFile("new.txt", "one\ntwo\nthree\nfour\nfive\nsix\nchanged\n");
        repo.Commit("Rename and edit");
        var second = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var operations = new FileHistoryOps(repo.Runner);

        using (var budget = new PatchReadBudget())
        {
            var commit = await operations.ReadCommitDiffBoundedAsync(repo.RepoPath, second, budget, "new.txt", "old.txt", cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.Complete, commit.Status);
            var file = Assert.Single(commit.Files);
            Assert.True(file.IsRenamed);
            Assert.Equal("old.txt", file.OldPath);
            Assert.Equal("new.txt", file.NewPath);
        }

        using (var budget = new PatchReadBudget())
        {
            var comparison = await operations.ReadComparisonDiffBoundedAsync(repo.RepoPath, first, second, budget, "new.txt", "old.txt", cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.Complete, comparison.Status);
            Assert.Equal("new.txt", Assert.Single(comparison.Files).NewPath);
        }

        using (var budget = new PatchReadBudget())
        {
            var root = await operations.ReadCommitDiffBoundedAsync(repo.RepoPath, first, budget, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.Complete, root.Status);
            var file = Assert.Single(root.Files);
            Assert.Equal("old.txt", file.NewPath);
            Assert.True(file.IsNewFile);
        }

        using (var limited = new PatchReadBudget(maxOutputBytes: 1, maxLineBytes: 4096))
        {
            var result = await operations.ReadCommitDiffBoundedAsync(repo.RepoPath, second, limited, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.LimitExceeded, result.Status);
            Assert.Empty(result.Files);
        }
    }

    [Fact]
    public async Task ReadHistoryAsync_RevisionLooksLikeOption_IsNotParsedAsOption()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        var operations = new FileHistoryOps(repo.Runner);

        await Assert.ThrowsAsync<GitException>(
            () => ReadAsync(operations, repo.RepoPath, new PathHistoryQuery("--all", "a.txt", IsFolder: false)));
    }
}
