using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.SubmoduleTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class SubmoduleOpsTests
{
    [Fact]
    public async Task IsSubmoduleAsync_ReturnsTrueOnlyForGitlinks()
    {
        using var child = CreateChild();
        using var parent = CreateParentWithSubmodule(child);
        var operations = new SubmoduleOps(parent.Runner);

        Assert.True(await operations.IsSubmoduleAsync(parent.RepoPath, SubmodulePath, TestContext.Current.CancellationToken));
        Assert.False(await operations.IsSubmoduleAsync(parent.RepoPath, "file.txt", TestContext.Current.CancellationToken));
        Assert.False(await operations.IsSubmoduleAsync(parent.RepoPath, "missing", TestContext.Current.CancellationToken));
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

        await new SubmoduleOps(holder.Runner).UpdateAsync(clonePath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("one", File.ReadAllText(Path.Combine(clonePath, "libs", "child", "child.txt")));
    }
}
