using Woodpile.Git.Model;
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
    public async Task SubmoduleParser_WithoutGitmodulesOrGitlink_ReturnsEmptyWithoutSubmoduleCommand()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var log = new MemoryCommandLog();
        var parser = new SubmoduleParser(new GitRunner(repo.Runner.ExecutablePath, log));

        var submodules = await parser.ReadAsync(repo.RepoPath);

        Assert.Empty(submodules);
        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains("submodule"));
        Assert.Contains(log.Entries, entry => entry.Arguments.Contains("ls-files"));
    }

    [Fact]
    public async Task SubmoduleParser_WithDeletedWorkingGitmodules_StillReturnsSubmodule()
    {
        using var child = new TempRepo();
        child.WriteFile("child.txt", "content");
        child.Commit("Child commit");
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Run("-c", "protocol.file.allow=always", "submodule", "--quiet", "add", child.RepoPath, "libs/child");
        repo.Commit("Add the submodule");
        File.Delete(Path.Combine(repo.RepoPath, ".gitmodules"));
        var parser = new SubmoduleParser(repo.Runner);

        var submodules = await parser.ReadAsync(repo.RepoPath);

        var submodule = Assert.Single(submodules);
        Assert.Equal("libs/child", submodule.Path);
        Assert.Equal(child.Run("rev-parse", "HEAD").StandardOutput.Trim(), submodule.Sha);
    }

    [Fact]
    public async Task SubmoduleParser_UninitializedSubmoduleWithoutGitmodules_StillReturnsSubmodule()
    {
        using var child = new TempRepo();
        child.WriteFile("child.txt", "content");
        child.Commit("Child commit");
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Run("-c", "protocol.file.allow=always", "submodule", "--quiet", "add", child.RepoPath, "libs/child");
        repo.Commit("Add the submodule");
        var clonePath = Directory.CreateTempSubdirectory("woodpile-submodule-clone-").FullName;
        try
        {
            repo.Run("-c", "protocol.file.allow=always", "clone", "--quiet", repo.RepoPath, clonePath);
            File.Delete(Path.Combine(clonePath, ".gitmodules"));
            Assert.False(File.Exists(Path.Combine(clonePath, "libs", "child", ".git")));
            var parser = new SubmoduleParser(repo.Runner);

            var submodules = await parser.ReadAsync(clonePath);

            var submodule = Assert.Single(submodules);
            Assert.Equal("libs/child", submodule.Path);
            Assert.Equal(SubmoduleState.Uninitialized, submodule.State);
        }
        finally
        {
            TestDirectory.Delete(clonePath);
        }
    }
}
