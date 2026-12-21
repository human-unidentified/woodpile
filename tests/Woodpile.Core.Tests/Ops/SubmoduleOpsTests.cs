using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class SubmoduleOpsTests
{
    private const string SubmodulePath = "libs/child";

    [Fact]
    public async Task IsSubmoduleAsync_ReturnsTrueOnlyForGitlinks()
    {
        using var child = CreateChild();
        using var parent = CreateParentWithSubmodule(child);
        var operations = new SubmoduleOps(parent.Runner);

        Assert.True(await operations.IsSubmoduleAsync(parent.RepoPath, SubmodulePath));
        Assert.False(await operations.IsSubmoduleAsync(parent.RepoPath, "file.txt"));
        Assert.False(await operations.IsSubmoduleAsync(parent.RepoPath, "missing"));
    }

    [Fact]
    public async Task ReadChangeAsync_Staged_ReturnsShasAndCommitsBetweenThem()
    {
        using var child = CreateChild();
        using var parent = CreateParentWithSubmodule(child);
        var oldSha = child.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var newSha = MoveSubmoduleToNewCommit(parent, child);
        parent.Run("add", SubmodulePath);

        var change = await new SubmoduleOps(parent.Runner).ReadChangeAsync(parent.RepoPath, SubmodulePath, staged: true);

        Assert.StartsWith(change.OldSha, oldSha);
        Assert.StartsWith(change.NewSha, newSha);
        Assert.True(change.OldSha.Length >= 7 && change.NewSha.Length >= 7);
        var commit = Assert.Single(change.Commits);
        Assert.EndsWith("Child second", commit);
    }

    // Git reports the new side of an unstaged submodule change as all zeros. The code reads HEAD of the submodule.
    [Fact]
    public async Task ReadChangeAsync_Unstaged_ReturnsSubmoduleHeadAndCommits()
    {
        using var child = CreateChild();
        using var parent = CreateParentWithSubmodule(child);
        var oldSha = child.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var newSha = MoveSubmoduleToNewCommit(parent, child);

        var change = await new SubmoduleOps(parent.Runner).ReadChangeAsync(parent.RepoPath, SubmodulePath, staged: false);

        Assert.StartsWith(change.OldSha, oldSha);
        Assert.Equal(newSha, change.NewSha);
        var commit = Assert.Single(change.Commits);
        Assert.EndsWith("Child second", commit);
    }

    [Fact]
    public async Task ReadChangeAsync_WithoutChange_ReturnsEmptyShas()
    {
        using var child = CreateChild();
        using var parent = CreateParentWithSubmodule(child);

        var change = await new SubmoduleOps(parent.Runner).ReadChangeAsync(parent.RepoPath, SubmodulePath, staged: false);

        Assert.Equal(string.Empty, change.OldSha);
        Assert.Equal(string.Empty, change.NewSha);
        Assert.Empty(change.Commits);
    }

    [Fact]
    public async Task UpdateAsync_InitializesSubmoduleInFreshClone()
    {
        using var child = CreateChild();
        using var parent = CreateParentWithSubmodule(child);
        using var holder = new TempRepo();
        var clonePath = Path.Combine(holder.RepoPath, "clone");
        holder.Run("clone", "--quiet", parent.RepoPath, clonePath);
        Assert.False(File.Exists(Path.Combine(clonePath, "libs", "child", "child.txt")));

        await new SubmoduleOps(holder.Runner).UpdateAsync(clonePath);

        Assert.Equal("one", File.ReadAllText(Path.Combine(clonePath, "libs", "child", "child.txt")));
    }

    private static TempRepo CreateChild()
    {
        var child = new TempRepo();
        child.WriteFile("child.txt", "one");
        child.Commit("Child first");
        return child;
    }

    private static TempRepo CreateParentWithSubmodule(TempRepo child)
    {
        var parent = new TempRepo();
        parent.WriteFile("file.txt", "parent");
        parent.Commit("Parent base");
        parent.Run("submodule", "--quiet", "add", child.RepoPath, SubmodulePath);
        parent.Commit("Add submodule");
        return parent;
    }

    private static string MoveSubmoduleToNewCommit(TempRepo parent, TempRepo child)
    {
        child.WriteFile("child.txt", "two");
        child.Commit("Child second");
        var newSha = child.Run("rev-parse", "HEAD").StandardOutput.Trim();
        parent.Run("-C", SubmodulePath, "fetch", "--quiet", "origin");
        parent.Run("-C", SubmodulePath, "checkout", "--quiet", newSha);
        return newSha;
    }
}
