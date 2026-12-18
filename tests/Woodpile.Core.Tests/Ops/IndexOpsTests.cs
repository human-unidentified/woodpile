using Woodpile.Core.Ops;
using Woodpile.Core.Parsing;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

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

        await index.StageAsync(repo.RepoPath, ["file.txt"]);
        var stagedStatus = await parser.ReadStatusAsync(repo.RepoPath);
        Assert.Contains(stagedStatus.Changes, c => c.Path == "file.txt" && c.IsStaged);

        await index.UnstageAsync(repo.RepoPath, ["file.txt"]);
        var unstagedStatus = await parser.ReadStatusAsync(repo.RepoPath);
        Assert.DoesNotContain(unstagedStatus.Changes, c => c.IsStaged);
        Assert.Contains(unstagedStatus.Changes, c => c.Path == "file.txt" && !c.IsStaged);
    }

    [Fact]
    public async Task RestoreWorktree_DiscardsTrackedChange()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "changed");

        await new IndexOps(repo.Runner).RestoreWorktreeAsync(repo.RepoPath, ["file.txt"]);

        Assert.Equal("base", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.Empty(status.Changes);
    }

    [Fact]
    public async Task RestoreAllWorktree_DiscardsTrackedChangesAndKeepsUntracked()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "changed");
        repo.WriteFile("new.txt", "untracked");
        var index = new IndexOps(repo.Runner);
        await index.StageAsync(repo.RepoPath, ["file.txt"]);
        repo.WriteFile("file.txt", "changed again");

        await index.RestoreAllWorktreeAsync(repo.RepoPath);

        Assert.Equal("base", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        Assert.Equal("untracked", File.ReadAllText(Path.Combine(repo.RepoPath, "new.txt")));
        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.DoesNotContain(status.Changes, change => change.Path == "file.txt");
        Assert.Contains(status.Changes, change => change.Path == "new.txt" && change.Status == Woodpile.Core.Model.FileChangeStatus.Untracked);
    }

    [Fact]
    public async Task UnstageInRepoWithoutCommits_UsesRmCachedFallback()
    {
        using var repo = new TempRepo();
        repo.WriteFile("new.txt", "content");
        var index = new IndexOps(repo.Runner);
        await index.StageAsync(repo.RepoPath, ["new.txt"]);

        await index.UnstageAsync(repo.RepoPath, ["new.txt"]);

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.Contains(status.Changes, c => c.Path == "new.txt" && !c.IsStaged && c.Status == Woodpile.Core.Model.FileChangeStatus.Untracked);
    }
}
