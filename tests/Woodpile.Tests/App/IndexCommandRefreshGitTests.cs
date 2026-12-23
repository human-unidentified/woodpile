using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class IndexCommandRefreshGitTests
{
    [Fact]
    public async Task StageAndUnstageOfASubmodule_RefreshTheSubmodules()
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        using var repo = SubmoduleTestHelpers.CreateParentWithSubmodule(child);
        SubmoduleTestHelpers.MoveSubmoduleToNewCommit(repo, child);
        var moved = await ReadStatusAsync(repo);

        repo.Run("add", "--", SubmoduleTestHelpers.SubmodulePath);
        var staged = await ReadStatusAsync(repo);
        repo.Run("reset", "--quiet", "--", SubmoduleTestHelpers.SubmodulePath);
        var unstaged = await ReadStatusAsync(repo);

        Assert.Equal(RepoChangeKind.Submodules, RefreshParts.AfterIndexCommand(moved, staged));
        Assert.Equal(RepoChangeKind.Submodules, RefreshParts.AfterIndexCommand(staged, unstaged));
    }

    [Fact]
    public async Task DiscardOrFirstStageOfASubmodule_RefreshesTheSubmodules()
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        using var repo = SubmoduleTestHelpers.CreateParentWithSubmodule(child);
        var clean = await ReadStatusAsync(repo);
        repo.Run("rm", "--quiet", "--cached", SubmoduleTestHelpers.SubmodulePath);
        var removed = await ReadStatusAsync(repo);

        Assert.Equal(RepoChangeKind.Submodules, RefreshParts.AfterIndexCommand(removed, clean));
        Assert.Equal(RepoChangeKind.Submodules, RefreshParts.AfterIndexCommand(clean, removed));
    }

    [Fact]
    public async Task StageOfAFile_RefreshesOnlyTheStatus()
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        using var repo = SubmoduleTestHelpers.CreateParentWithSubmodule(child);
        repo.WriteFile("file.txt", "changed");
        var changed = await ReadStatusAsync(repo);
        repo.Run("add", "--", "file.txt");
        var staged = await ReadStatusAsync(repo);

        Assert.Equal(RepoChangeKind.None, RefreshParts.AfterIndexCommand(changed, staged));
    }

    private static Task<RepoStatus> ReadStatusAsync(TempRepo repo) =>
        new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
}
