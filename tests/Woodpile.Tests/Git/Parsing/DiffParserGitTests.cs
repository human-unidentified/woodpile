using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class DiffParserGitTests
{
    [Fact]
    public async Task ReadDiffsAsync_IntegrationWithTempRepo()
    {
        using var repo = new TempRepo();
        repo.WriteFile("tracked.txt", "one\ntwo\n");
        repo.Commit("Base commit");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        repo.WriteFile("tracked.txt", "one\nthree\n");
        var parser = new DiffParser(repo.Runner);
        var working = await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var workingFile = Assert.Single(working);
        Assert.Equal("tracked.txt", workingFile.NewPath);
        Assert.Contains(workingFile.Hunks[0].Lines, l => l.Kind == DiffLineKind.Removed && l.Text == "two");
        Assert.Contains(workingFile.Hunks[0].Lines, l => l.Kind == DiffLineKind.Added && l.Text == "three");

        repo.WriteFile("added.txt", "hello\n");
        repo.Run("add", "added.txt");
        var staged = await parser.ReadWorkingDiffAsync(repo.RepoPath, staged: true, cancellationToken: TestContext.Current.CancellationToken);
        var stagedFile = Assert.Single(staged);
        Assert.Equal("added.txt", stagedFile.NewPath);
        Assert.True(stagedFile.IsNewFile);

        var commitDiff = await parser.ReadCommitDiffAsync(repo.RepoPath, head, cancellationToken: TestContext.Current.CancellationToken);
        var commitFile = Assert.Single(commitDiff);
        Assert.Equal("tracked.txt", commitFile.NewPath);
        Assert.True(commitFile.IsNewFile);

        var commitChanges = await parser.ReadCommitFileChangesAsync(repo.RepoPath, head, TestContext.Current.CancellationToken);
        var change = Assert.Single(commitChanges);
        Assert.Equal("tracked.txt", change.Path);
        Assert.Equal(FileChangeStatus.Added, change.Status);
    }

    [Fact]
    public async Task ReadWorkingDiffAsync_StagedPureRenameWithBothPaths_HasNoHunks()
    {
        using var repo = new TempRepo();
        const string oldPath = "старый файл.txt";
        const string newPath = "новый файл.txt";
        repo.WriteFile(oldPath, "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        repo.Commit("Base commit");
        repo.Run("mv", oldPath, newPath);

        var parser = new DiffParser(repo.Runner);
        var files = await parser.ReadWorkingDiffAsync(repo.RepoPath, newPath, staged: true, oldPath: oldPath, cancellationToken: TestContext.Current.CancellationToken);

        var file = Assert.Single(files);
        Assert.True(file.IsRenamed);
        Assert.Equal(oldPath, file.OldPath);
        Assert.Equal(newPath, file.NewPath);
        Assert.Empty(file.Hunks);
    }

    [Fact]
    public async Task ReadWorkingDiffAsync_StagedRenameWithOneEditedLine_HasOneHunkPair()
    {
        using var repo = new TempRepo();
        const string oldPath = "old name.txt";
        const string newPath = "new name.txt";
        repo.WriteFile(oldPath, "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        repo.Commit("Base commit");
        repo.Run("mv", oldPath, newPath);
        repo.WriteFile(newPath, "one\ntwo\nthree\nfour\nfive\nsix\nchanged\n");
        repo.Run("add", newPath);

        var parser = new DiffParser(repo.Runner);
        var files = await parser.ReadWorkingDiffAsync(repo.RepoPath, newPath, staged: true, oldPath: oldPath, cancellationToken: TestContext.Current.CancellationToken);

        var file = Assert.Single(files);
        Assert.True(file.IsRenamed);
        var hunk = Assert.Single(file.Hunks);
        Assert.Equal(DiffLineKind.HunkHeader, hunk.Lines[0].Kind);
        Assert.Equal(new DiffLine(DiffLineKind.Removed, 7, null, "seven"), Assert.Single(hunk.Lines, line => line.Kind == DiffLineKind.Removed));
        Assert.Equal(new DiffLine(DiffLineKind.Added, null, 7, "changed"), Assert.Single(hunk.Lines, line => line.Kind == DiffLineKind.Added));
    }

    [Fact]
    public async Task ReadCommitAndComparisonDiffs_RenamedFileWithBothPaths_HasNoHunks()
    {
        using var repo = new TempRepo();
        const string oldPath = "старый файл.txt";
        const string newPath = "новый файл.txt";
        repo.WriteFile(oldPath, "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        repo.Commit("Base commit");
        var baseSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("mv", oldPath, newPath);
        repo.Commit("Rename only");
        var headSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var parser = new DiffParser(repo.Runner);
        var change = Assert.Single(await parser.ReadCommitFileChangesAsync(repo.RepoPath, headSha, TestContext.Current.CancellationToken));
        Assert.Equal(FileChangeStatus.Renamed, change.Status);
        Assert.Equal(oldPath, change.OldPath);
        Assert.Equal(newPath, change.Path);

        var commitFile = Assert.Single(await parser.ReadCommitDiffAsync(repo.RepoPath, headSha, change.Path, change.OldPath, cancellationToken: TestContext.Current.CancellationToken));
        Assert.True(commitFile.IsRenamed);
        Assert.Equal(oldPath, commitFile.OldPath);
        Assert.Equal(newPath, commitFile.NewPath);
        Assert.Empty(commitFile.Hunks);

        var comparisonFile = Assert.Single(await parser.ReadComparisonDiffAsync(repo.RepoPath, baseSha, headSha, change.Path, change.OldPath, cancellationToken: TestContext.Current.CancellationToken));
        Assert.True(comparisonFile.IsRenamed);
        Assert.Empty(comparisonFile.Hunks);
    }

    [Fact]
    public async Task ReadCommitDiffAsync_RenamedAndEditedFile_HasOneHunkPair()
    {
        using var repo = new TempRepo();
        const string oldPath = "old file.txt";
        const string newPath = "new file.txt";
        repo.WriteFile(oldPath, "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        repo.Commit("Base commit");
        repo.Run("mv", oldPath, newPath);
        repo.WriteFile(newPath, "one\ntwo\nthree\nfour\nfive\nsix\nchanged\n");
        repo.Commit("Rename and edit");
        var headSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var parser = new DiffParser(repo.Runner);
        var file = Assert.Single(await parser.ReadCommitDiffAsync(repo.RepoPath, headSha, newPath, oldPath, cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(file.IsRenamed);
        var hunk = Assert.Single(file.Hunks);
        Assert.Equal(new DiffLine(DiffLineKind.Removed, 7, null, "seven"), Assert.Single(hunk.Lines, line => line.Kind == DiffLineKind.Removed));
        Assert.Equal(new DiffLine(DiffLineKind.Added, null, 7, "changed"), Assert.Single(hunk.Lines, line => line.Kind == DiffLineKind.Added));
    }

    [Fact]
    public async Task ReadCommitDiffAsync_MultiplePaths_ReturnsOnlySelectedFiles()
    {
        using var repo = new TempRepo();
        repo.WriteFile("one.txt", "one\n");
        repo.WriteFile("two.txt", "two\n");
        repo.WriteFile("three.txt", "three\n");
        repo.Commit("Base commit");
        repo.WriteFile("one.txt", "one changed\n");
        repo.WriteFile("two.txt", "two changed\n");
        repo.WriteFile("three.txt", "three changed\n");
        repo.Commit("Change all");
        var headSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var parser = new DiffParser(repo.Runner);
        var files = await parser.ReadCommitDiffAsync(repo.RepoPath, headSha, ["one.txt", "three.txt"], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2, files.Count);
        Assert.Contains(files, file => file.NewPath == "one.txt");
        Assert.Contains(files, file => file.NewPath == "three.txt");
        Assert.DoesNotContain(files, file => file.NewPath == "two.txt");
    }
}
