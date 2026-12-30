using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class WorktreeAndSubmoduleParserGitTests
{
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
    public async Task SubmoduleParser_WithoutGitmodules_ReturnsEmptyWithoutRunningGit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var log = new MemoryCommandLog();
        var parser = new SubmoduleParser(new GitRunner(repo.Runner.ExecutablePath, log));

        var submodules = await parser.ReadAsync(repo.RepoPath);

        Assert.Empty(submodules);
        Assert.Empty(log.Entries);
    }
}
