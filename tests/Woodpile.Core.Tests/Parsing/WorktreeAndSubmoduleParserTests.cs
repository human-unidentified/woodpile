using Woodpile.Core.Model;
using Woodpile.Core.Parsing;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Parsing;

public sealed class WorktreeAndSubmoduleParserTests
{
    [Fact]
    public void WorktreeParser_ParsesMainLinkedLockedDetachedAndPrunable()
    {
        const string output = """
            worktree C:/src/app
            HEAD 1111111111111111111111111111111111111111
            branch refs/heads/main

            worktree C:/src/app/.worktrees/feature-test
            HEAD 2222222222222222222222222222222222222222
            branch refs/heads/feature/test
            locked reason text

            worktree C:/src/app/.worktrees/detached
            HEAD 3333333333333333333333333333333333333333
            detached
            prunable gitdir file points to non-existent location
            """;

        var worktrees = WorktreeParser.Parse(output);

        Assert.Equal(3, worktrees.Count);
        Assert.True(worktrees[0].IsMain);
        Assert.Equal("C:/src/app", worktrees[0].Path);
        Assert.Equal("main", worktrees[0].Branch);
        Assert.False(worktrees[0].IsLocked);

        Assert.False(worktrees[1].IsMain);
        Assert.Equal("feature/test", worktrees[1].Branch);
        Assert.True(worktrees[1].IsLocked);
        Assert.False(worktrees[1].IsPrunable);

        Assert.Null(worktrees[2].Branch);
        Assert.True(worktrees[2].IsPrunable);
        Assert.Equal("3333333333333333333333333333333333333333", worktrees[2].HeadSha);
    }

    [Fact]
    public async Task WorktreeParser_ReadAsync_ReturnsCurrentWorktree()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");

        var parser = new WorktreeParser(repo.Runner);
        var worktrees = await parser.ReadAsync(repo.RepoPath);

        var worktree = Assert.Single(worktrees);
        Assert.True(worktree.IsMain);
        Assert.Equal("main", worktree.Branch);
        Assert.Equal(Path.GetFullPath(repo.RepoPath), Path.GetFullPath(worktree.Path));
        if (OperatingSystem.IsWindows())
        {
            Assert.DoesNotContain('/', worktree.Path);
        }

        Assert.Equal(40, worktree.HeadSha.Length);
    }

    [Fact]
    public void SubmoduleParser_ParsesAllStatesAndPathsWithSpaces()
    {
        const string sha1 = "1111111111111111111111111111111111111111";
        const string sha2 = "2222222222222222222222222222222222222222";
        const string output =
            $" {sha1} libs/normal\n" +
            $"+{sha2} libs/modified path\n" +
            $"-{sha1} libs/uninitialized\n" +
            $"U{sha2} libs/conflict\n";

        var submodules = SubmoduleParser.Parse(output);

        Assert.Equal(4, submodules.Count);
        Assert.Equal(new SubmoduleInfo("libs/normal", sha1, SubmoduleState.Ok), submodules[0]);
        Assert.Equal(new SubmoduleInfo("libs/modified path", sha2, SubmoduleState.Modified), submodules[1]);
        Assert.Equal(SubmoduleState.Uninitialized, submodules[2].State);
        Assert.Equal(SubmoduleState.Conflict, submodules[3].State);
    }

    [Fact]
    public void SubmoduleParser_StripsDescribeSuffixFromPath()
    {
        const string sha = "3333333333333333333333333333333333333333";
        var output = $" {sha} libs/sub (heads/main)\n+{sha} libs/other path (v1.2-3-gabc)\n";

        var submodules = SubmoduleParser.Parse(output);

        Assert.Equal(2, submodules.Count);
        Assert.Equal("libs/sub", submodules[0].Path);
        Assert.Equal("libs/other path", submodules[1].Path);
    }

    [Fact]
    public void SubmoduleParser_EmptyOutput_ReturnsEmptyList()
    {
        Assert.Empty(SubmoduleParser.Parse(string.Empty));
    }
}
