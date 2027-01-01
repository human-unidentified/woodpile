using Woodpile.Git.Ops;
using static Woodpile.Tests.Git.Ops.SubmoduleTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class SubmoduleChangeTests
{
    [Fact]
    public async Task ReadChangeAsync_Staged_ReturnsShasAndCommitsBetweenThem()
    {
        using var child = CreateChild();
        using var parent = CreateParentWithSubmodule(child);
        var oldSha = child.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var newSha = MoveSubmoduleToNewCommit(parent, child);
        parent.Run("add", SubmodulePath);

        var change = await new SubmoduleOps(parent.Runner).ReadChangeAsync(parent.RepoPath, SubmodulePath, staged: true, cancellationToken: TestContext.Current.CancellationToken);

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

        var change = await new SubmoduleOps(parent.Runner).ReadChangeAsync(parent.RepoPath, SubmodulePath, staged: false, cancellationToken: TestContext.Current.CancellationToken);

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

        var change = await new SubmoduleOps(parent.Runner).ReadChangeAsync(parent.RepoPath, SubmodulePath, staged: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(string.Empty, change.OldSha);
        Assert.Equal(string.Empty, change.NewSha);
        Assert.Empty(change.Commits);
    }
}
