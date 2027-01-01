using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class IndexOpsTests
{
    [Fact]
    public async Task StageAndUnstageFile_MovesBetweenLists()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "changed");
        var parser = new StatusParser(repo.Runner);
        var index = new IndexOps(repo.Runner);

        await index.StageAsync(repo.RepoPath, ["file.txt"], cancellationToken: TestContext.Current.CancellationToken);
        var stagedStatus = await parser.ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(stagedStatus.Changes, c => c.Path == "file.txt" && c.IsStaged);

        await index.UnstageAsync(repo.RepoPath, ["file.txt"], cancellationToken: TestContext.Current.CancellationToken);
        var unstagedStatus = await parser.ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.DoesNotContain(unstagedStatus.Changes, c => c.IsStaged);
        Assert.Contains(unstagedStatus.Changes, c => c.Path == "file.txt" && !c.IsStaged);
    }

    [Fact]
    public async Task UnstageAllAsync_HeadTreeObjectCorrupt_ThrowsAndKeepsIndex()
    {
        using var repo = new TempRepo();
        await StageWithCorruptHeadTreeAsync(repo);
        var log = new MemoryCommandLog();
        var index = new IndexOps(new GitRunner(repo.Runner.ExecutablePath, log));

        await Assert.ThrowsAsync<GitException>(() => index.UnstageAllAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));

        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains("rm"));
        Assert.Equal("file.txt", repo.Run("ls-files").StandardOutput.Trim());
    }

    [Fact]
    public async Task UnstageAsync_HeadTreeObjectCorrupt_ThrowsAndKeepsIndex()
    {
        using var repo = new TempRepo();
        await StageWithCorruptHeadTreeAsync(repo);
        var log = new MemoryCommandLog();
        var index = new IndexOps(new GitRunner(repo.Runner.ExecutablePath, log));

        await Assert.ThrowsAsync<GitException>(() => index.UnstageAsync(repo.RepoPath, ["file.txt"], cancellationToken: TestContext.Current.CancellationToken));

        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains("rm"));
        Assert.Equal("file.txt", repo.Run("ls-files").StandardOutput.Trim());
    }

    [Fact]
    public async Task UnstageAllAsync_UnbornHead_RemovesFilesFromIndex()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        var index = new IndexOps(repo.Runner);
        await index.StageAsync(repo.RepoPath, ["file.txt"], cancellationToken: TestContext.Current.CancellationToken);

        await index.UnstageAllAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(string.Empty, repo.Run("ls-files").StandardOutput.Trim());
    }

    [Fact]
    public async Task UnstageAsync_UnbornHead_RemovesFileFromIndex()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.WriteFile("other.txt", "other");
        var index = new IndexOps(repo.Runner);
        await index.StageAsync(repo.RepoPath, ["file.txt", "other.txt"], cancellationToken: TestContext.Current.CancellationToken);

        await index.UnstageAsync(repo.RepoPath, ["file.txt"], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("other.txt", repo.Run("ls-files").StandardOutput.Trim());
    }

    // Git's own "rm --cached" also fails here, so the test checks that the fallback is not tried.
    private static async Task StageWithCorruptHeadTreeAsync(TempRepo repo)
    {
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "staged");
        var index = new IndexOps(repo.Runner);
        await index.StageAsync(repo.RepoPath, ["file.txt"]);
        var treeSha = repo.Run("rev-parse", "HEAD^{tree}").StandardOutput.Trim();
        var treeObject = Path.Combine(repo.RepoPath, ".git", "objects", treeSha[..2], treeSha[2..]);
        File.SetAttributes(treeObject, FileAttributes.Normal);
        File.WriteAllText(treeObject, "not a git object");
    }

    [Fact]
    public async Task RestoreWorktree_DiscardsTrackedChange()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "changed");

        await new IndexOps(repo.Runner).RestoreWorktreeAsync(repo.RepoPath, ["file.txt"], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("base", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(status.Changes);
    }

    [Fact]
    public async Task RestoreIndexAndWorktree_DiscardsTrackedChangesAndKeepsUntracked()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "changed");
        repo.WriteFile("new.txt", "untracked");
        var index = new IndexOps(repo.Runner);
        await index.StageAsync(repo.RepoPath, ["file.txt"], cancellationToken: TestContext.Current.CancellationToken);
        repo.WriteFile("file.txt", "changed again");

        await index.RestoreIndexAndWorktreeAsync(repo.RepoPath, ["file.txt"], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("base", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        Assert.Equal("untracked", File.ReadAllText(Path.Combine(repo.RepoPath, "new.txt")));
        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.DoesNotContain(status.Changes, change => change.Path == "file.txt");
        Assert.Contains(status.Changes, change => change.Path == "new.txt" && change.Status == Woodpile.Git.Model.FileChangeStatus.Untracked);
    }

    [Fact]
    public async Task RestoreIndexAndWorktree_ChangesOnlyTheNamedPaths()
    {
        using var repo = new TempRepo();
        repo.WriteFile("deleted.txt", "deleted");
        repo.WriteFile("old.txt", "renamed");
        repo.WriteFile("later.txt", "base");
        repo.Commit("Base");
        repo.Run("rm", "--quiet", "deleted.txt");
        repo.Run("mv", "old.txt", "new.txt");
        repo.WriteFile("added.txt", "added");
        repo.Run("add", "added.txt");
        repo.WriteFile("later.txt", "edited after the question");

        await new IndexOps(repo.Runner).RestoreIndexAndWorktreeAsync(repo.RepoPath, ["deleted.txt", "new.txt", "old.txt", "added.txt"], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("edited after the question", File.ReadAllText(Path.Combine(repo.RepoPath, "later.txt")));
        Assert.Equal(" M later.txt\0", repo.Run("status", "--porcelain", "-z").StandardOutput);
    }

    [Fact]
    public async Task StageUnstageAndDiscard_TreatSpecialCharactersInPathsLiterally()
    {
        using var repo = new TempRepo();
        repo.WriteFile("data[1].txt", "base1");
        repo.WriteFile("data1.txt", "base2");
        repo.Commit("Base");
        repo.WriteFile("data[1].txt", "changed1");
        repo.WriteFile("data1.txt", "changed2");
        var parser = new StatusParser(repo.Runner);
        var index = new IndexOps(repo.Runner);

        await index.StageAsync(repo.RepoPath, ["data[1].txt"], cancellationToken: TestContext.Current.CancellationToken);
        var staged = await parser.ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(staged.Changes, c => c.Path == "data[1].txt" && c.IsStaged);
        Assert.Contains(staged.Changes, c => c.Path == "data1.txt" && !c.IsStaged);

        await index.UnstageAsync(repo.RepoPath, ["data[1].txt"], cancellationToken: TestContext.Current.CancellationToken);
        var unstaged = await parser.ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(unstaged.Changes, c => c.Path == "data[1].txt" && !c.IsStaged);
        Assert.Contains(unstaged.Changes, c => c.Path == "data1.txt" && !c.IsStaged);

        await index.RestoreWorktreeAsync(repo.RepoPath, ["data[1].txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("base1", File.ReadAllText(Path.Combine(repo.RepoPath, "data[1].txt")));
        Assert.Equal("changed2", File.ReadAllText(Path.Combine(repo.RepoPath, "data1.txt")));
    }

    [Fact]
    public async Task CrlfFile_DiscardHunk_RestoresOnlyThatHunk()
    {
        using var repo = new TempRepo();
        var baseText = string.Concat(Enumerable.Range(1, 30).Select(i => $"line {i}\r\n"));
        repo.WriteFile("file.txt", baseText);
        repo.Commit("Base");
        var modified = baseText
            .Replace("line 2\r\n", "changed one\r\n")
            .Replace("line 15\r\n", "changed two\r\n");
        repo.WriteFile("file.txt", modified);

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).Single();
        Assert.Equal(2, diff.Hunks.Count);
        var patch = PatchBuilder.BuildHunk(diff, 0, reverse: false);
        await new IndexOps(repo.Runner).ApplyPatchToWorktreeAsync(repo.RepoPath, patch, reverse: true, cancellationToken: TestContext.Current.CancellationToken);

        var content = File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt"));
        Assert.Contains("line 2\r\n", content);
        Assert.DoesNotContain("changed one", content);
        Assert.Contains("changed two\r\n", content);
        Assert.Contains("line 1\r\n", content);
    }

    [Fact]
    public async Task UnstageInRepoWithoutCommits_UsesRmCachedFallback()
    {
        using var repo = new TempRepo();
        repo.WriteFile("new.txt", "content");
        var index = new IndexOps(repo.Runner);
        await index.StageAsync(repo.RepoPath, ["new.txt"], cancellationToken: TestContext.Current.CancellationToken);

        await index.UnstageAsync(repo.RepoPath, ["new.txt"], cancellationToken: TestContext.Current.CancellationToken);

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(status.Changes, c => c.Path == "new.txt" && !c.IsStaged && c.Status == Woodpile.Git.Model.FileChangeStatus.Untracked);
    }

    [Fact]
    public async Task StageAllAsync_StagesNewModifiedAndDeletedFiles()
    {
        using var repo = new TempRepo();
        repo.WriteFile("modified.txt", "base");
        repo.WriteFile("deleted.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("modified.txt", "changed");
        File.Delete(Path.Combine(repo.RepoPath, "deleted.txt"));
        repo.WriteFile("new.txt", "new");

        await new IndexOps(repo.Runner).StageAllAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(["deleted.txt", "modified.txt", "new.txt"], status.Changes.Where(c => c.IsStaged).Select(c => c.Path).Order().ToArray());
        Assert.DoesNotContain(status.Changes, change => !change.IsStaged);
    }

    [Fact]
    public async Task UnstageAllAsync_KeepsWorkingTreeContent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "changed");
        repo.WriteFile("new.txt", "new");
        var index = new IndexOps(repo.Runner);
        await index.StageAllAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        await index.UnstageAllAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.DoesNotContain(status.Changes, change => change.IsStaged);
        Assert.Contains(status.Changes, change => change.Path == "file.txt" && change.Status == Woodpile.Git.Model.FileChangeStatus.Modified);
        Assert.Contains(status.Changes, change => change.Path == "new.txt" && change.Status == Woodpile.Git.Model.FileChangeStatus.Untracked);
        Assert.Equal("changed", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task UnstageAllAsync_InRepoWithoutCommits_UsesRmCachedFallback()
    {
        using var repo = new TempRepo();
        repo.WriteFile("one.txt", "one");
        repo.WriteFile("two.txt", "two");
        var index = new IndexOps(repo.Runner);
        await index.StageAllAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        await index.UnstageAllAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, status.Changes.Count(change => !change.IsStaged && change.Status == Woodpile.Git.Model.FileChangeStatus.Untracked));
        Assert.DoesNotContain(status.Changes, change => change.IsStaged);
    }

    [Fact]
    public async Task StageAndUnstageAsync_LongPathList_PassesPathspecThroughStdin()
    {
        using var repo = new TempRepo();
        var paths = new List<string>();
        for (var i = 0; i < 3000; i++)
        {
            var path = $"d{i / 50:D2}/{i:D4}{new string('x', 88)}.txt";
            Assert.Equal(100, path.Length);
            paths.Add(path);
            repo.WriteFile(path, "content");
        }

        var parser = new StatusParser(repo.Runner);
        var index = new IndexOps(repo.Runner);
        await index.StageAsync(repo.RepoPath, paths, cancellationToken: TestContext.Current.CancellationToken);
        var staged = await parser.ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(3000, staged.Changes.Count(change => change.IsStaged));

        await index.UnstageAsync(repo.RepoPath, paths, cancellationToken: TestContext.Current.CancellationToken);
        var unstaged = await parser.ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.DoesNotContain(unstaged.Changes, change => change.IsStaged);
    }

    [Fact]
    public async Task StageAsync_EmptyPathList_DoesNothing()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        var index = new IndexOps(repo.Runner);

        await index.StageAsync(repo.RepoPath, [], cancellationToken: TestContext.Current.CancellationToken);
        await index.UnstageAsync(repo.RepoPath, [], cancellationToken: TestContext.Current.CancellationToken);

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.DoesNotContain(status.Changes, change => change.IsStaged);
    }
}
