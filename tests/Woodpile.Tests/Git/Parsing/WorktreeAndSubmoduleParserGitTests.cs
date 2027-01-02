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
        var worktrees = await parser.ReadAsync(repo.RepoPath, TestContext.Current.CancellationToken);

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

    [Theory]
    [InlineData(null, true)]
    [InlineData("2.36.0", true)]
    [InlineData("2.35.8", false)]
    [InlineData("2.32.0", false)]
    public async Task WorktreeParser_ReadAsync_AsksForNulFieldsFromGit236(string? version, bool nulFields)
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var linked = Path.Combine(repo.RepoPath, ".git", "linked копия 'one'");
        repo.Run("worktree", "add", "--quiet", "-b", "linked", linked);
        var log = new MemoryCommandLog();
        var runner = new GitRunner(
            repo.Runner.ExecutablePath,
            log,
            version: version is null ? null : GitVersion.Parse(version));

        var worktrees = await new WorktreeParser(runner).ReadAsync(repo.RepoPath, TestContext.Current.CancellationToken);

        Assert.Equal(nulFields, Assert.Single(log.Entries).Arguments.Contains("-z"));
        Assert.Equal(["main", "linked"], worktrees.Select(worktree => worktree.Branch));
        Assert.Equal(Path.GetFullPath(linked), worktrees[1].Path);
    }

    [NeedsFact(MachineAbility.LineBreakInPath)]
    public async Task WorktreeParser_ReadAsync_KeepsLineBreaksTabsAndQuotesInPath()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var folder = Directory.CreateTempSubdirectory("woodpile-worktree-").FullName;
        try
        {
            var linked = Path.Combine(folder, "a\nb\t\"c\"\r");
            repo.Run("worktree", "add", "--quiet", "-b", "linked", linked);
            repo.Run("worktree", "lock", "--reason", "two\n\nworktree lines", linked);

            var worktrees = await new WorktreeParser(repo.Runner).ReadAsync(repo.RepoPath);

            Assert.Equal(2, worktrees.Count);
            Assert.EndsWith("/a\nb\t\"c\"\r", worktrees[1].Path, StringComparison.Ordinal);
            Assert.True(Directory.Exists(worktrees[1].Path));
            Assert.Equal("linked", worktrees[1].Branch);
            Assert.True(worktrees[1].IsLocked);
        }
        finally
        {
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public async Task WorktreeParser_ReadAsync_InSubmodule_ReturnsCheckoutFolderAsMainWorktree()
    {
        using var library = new TempRepo();
        library.WriteFile("lib.txt", "content");
        library.Commit("Library commit");
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Run("-c", "protocol.file.allow=always", "submodule", "--quiet", "add", library.RepoPath, "libs/sub");
        var submodule = Path.Combine(repo.RepoPath, "libs", "sub");

        var worktrees = await new WorktreeParser(repo.Runner).ReadAsync(submodule, TestContext.Current.CancellationToken);

        Assert.Equal(Path.GetFullPath(submodule), Assert.Single(worktrees).Path);
    }

    [Fact]
    public async Task SubmoduleParser_WithoutGitmodulesOrGitlink_ReturnsEmptyWithoutSubmoduleCommand()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var log = new MemoryCommandLog();
        var parser = new SubmoduleParser(new GitRunner(repo.Runner.ExecutablePath, log));

        var submodules = await parser.ReadAsync(repo.RepoPath, TestContext.Current.CancellationToken);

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

        var submodules = await parser.ReadAsync(repo.RepoPath, TestContext.Current.CancellationToken);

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

            var submodules = await parser.ReadAsync(clonePath, TestContext.Current.CancellationToken);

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
