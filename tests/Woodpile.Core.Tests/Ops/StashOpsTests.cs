using Woodpile.Core.Model;
using Woodpile.Core.Ops;
using Woodpile.Core.Parsing;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class StashOpsTests
{
    [Fact]
    public async Task CreateListDiffPop_WorksWithUntrackedFile()
    {
        using var repo = new TempRepo();
        repo.WriteFile("tracked.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("tracked.txt", "changed");
        repo.WriteFile("new.txt", "untracked");
        var operations = new StashOps(repo.Runner);

        await operations.CreateAsync(repo.RepoPath, "My stash", includeUntracked: true);

        var stashes = await operations.ListAsync(repo.RepoPath);
        var entry = Assert.Single(stashes);
        Assert.Equal("stash@{0}", entry.RefName);
        Assert.Contains("My stash", entry.Message);
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "new.txt")));
        Assert.Equal("base", File.ReadAllText(Path.Combine(repo.RepoPath, "tracked.txt")));

        var files = await operations.ReadDiffAsync(repo.RepoPath, entry.RefName);
        Assert.Contains(files, file => file.NewPath == "tracked.txt");

        await operations.PopAsync(repo.RepoPath, entry.RefName);

        Assert.Equal("changed", File.ReadAllText(Path.Combine(repo.RepoPath, "tracked.txt")));
        Assert.Equal("untracked", File.ReadAllText(Path.Combine(repo.RepoPath, "new.txt")));
        Assert.Empty(await operations.ListAsync(repo.RepoPath));
    }

    [Fact]
    public async Task ReadDiff_IncludesUntrackedFiles()
    {
        using var repo = new TempRepo();
        repo.WriteFile("tracked.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("new.txt", "untracked");
        var operations = new StashOps(repo.Runner);
        await operations.CreateAsync(repo.RepoPath, "With untracked", includeUntracked: true);

        var files = await operations.ReadDiffAsync(repo.RepoPath, "stash@{0}");

        Assert.Contains(files, file => file.NewPath == "new.txt");
    }

    [Fact]
    public async Task Apply_KeepsStash_DropRemovesIt()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "changed");
        var operations = new StashOps(repo.Runner);
        await operations.CreateAsync(repo.RepoPath, "Keep me");

        await operations.ApplyAsync(repo.RepoPath, "stash@{0}");

        Assert.Equal("changed", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        Assert.Single(await operations.ListAsync(repo.RepoPath));

        await operations.DropAsync(repo.RepoPath, "stash@{0}");
        Assert.Empty(await operations.ListAsync(repo.RepoPath));
    }

    [Fact]
    public async Task ApplyConflict_LeavesUnmergedChanges()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "stashed");
        var operations = new StashOps(repo.Runner);
        await operations.CreateAsync(repo.RepoPath, "Conflict stash");

        repo.WriteFile("file.txt", "committed");
        repo.Commit("Conflicting change");

        await operations.ApplyAsync(repo.RepoPath, "stash@{0}");

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.Contains(status.Changes, change => change.Path == "file.txt" && change.Status == FileChangeStatus.Unmerged);
        Assert.Single(await operations.ListAsync(repo.RepoPath));
    }
}
