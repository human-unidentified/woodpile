using Woodpile.App.ViewModels;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class RepositoryPathSafetyTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("woodpile-path-").FullName;

    public void Dispose() => TestDirectory.Delete(_root);

    [Theory]
    [InlineData("a.txt", true)]
    [InlineData("dir/a.txt", true)]
    [InlineData("", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("C:/outside.txt", false)]
    [InlineData("../outside.txt", false)]
    [InlineData("dir/../outside.txt", false)]
    [InlineData("dir//a.txt", false)]
    [InlineData("dir\\a.txt", false)]
    [InlineData(".git/config", false)]
    [InlineData("dir/.git/config", false)]
    [InlineData("dir/./a.txt", false)]
    [InlineData("dir/", false)]
    public void IsValidGitPath_KeepsFilesInsideTheRepository(string path, bool valid)
    {
        Assert.Equal(valid, RepositoryPathSafety.IsValidGitPath(path));
    }

    [Fact]
    public void CheckWorkingFile_AcceptsAnExistingRegularFile()
    {
        Directory.CreateDirectory(Path.Combine(_root, "dir"));
        File.WriteAllText(Path.Combine(_root, "dir", "a.txt"), "one");

        var check = RepositoryPathSafety.CheckWorkingFile(_root, "dir/a.txt");

        Assert.True(check.IsSafe);
        Assert.Equal(Path.Combine(_root, "dir", "a.txt"), check.FullPath);
    }

    [Fact]
    public void CheckWorkingFile_RejectsMissingFileFolderAndTraversal()
    {
        Directory.CreateDirectory(Path.Combine(_root, "dir"));
        File.WriteAllText(Path.Combine(_root, "a.txt"), "one");

        Assert.Equal(RepositoryPathSafety.MissingFileReason, RepositoryPathSafety.CheckWorkingFile(_root, "missing.txt").Reason);
        Assert.Equal(RepositoryPathSafety.FolderNotFileReason, RepositoryPathSafety.CheckWorkingFile(_root, "dir").Reason);
        Assert.False(RepositoryPathSafety.CheckWorkingFile(_root, "../outside.txt").IsSafe);
        Assert.False(RepositoryPathSafety.CheckWorkingFile(_root, "a.txt/child").IsSafe);
    }

    [Fact]
    public void CheckWorkingFile_RejectsFilesInsideASubmoduleFolder()
    {
        var submodule = Path.Combine(_root, "sub");
        Directory.CreateDirectory(submodule);
        File.WriteAllText(Path.Combine(submodule, ".git"), "gitdir: ../.git/modules/sub");
        File.WriteAllText(Path.Combine(submodule, "a.txt"), "one");

        var check = RepositoryPathSafety.CheckWorkingFile(_root, "sub/a.txt");

        Assert.False(check.IsSafe);
        Assert.Equal(RepositoryPathSafety.SubmoduleReason, check.Reason);
        Assert.Equal(RepositoryPathSafety.SubmoduleReason, RepositoryPathSafety.CheckWorkingFile(_root, "sub").Reason);
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData(true)]
    [InlineData(false)]
    public void CheckWorkingFile_RejectsALinkAtTheRepositoryRootOrItsAncestor(bool rootLink)
    {
        var real = Path.Combine(_root, "real");
        var repo = Path.Combine(real, "repo");
        Directory.CreateDirectory(repo);
        File.WriteAllText(Path.Combine(repo, "a.txt"), "one");
        string repoPath;
        if (rootLink)
        {
            repoPath = Path.Combine(_root, "repo-link");
            Directory.CreateSymbolicLink(repoPath, repo);
        }
        else
        {
            repoPath = Path.Combine(_root, "linked", "repo");
            Directory.CreateSymbolicLink(Path.Combine(_root, "linked"), real);
        }

        var check = RepositoryPathSafety.CheckWorkingFile(repoPath, "a.txt");

        Assert.False(check.IsSafe);
        Assert.Equal(RepositoryPathSafety.LinkInPathReason, check.Reason);
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData(true)]
    [InlineData(false)]
    public void CheckWorkingFile_RejectsALinkAtTheFileOrAnAncestor(bool fileLink)
    {
        var outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "target.txt"), "secret");
        var repo = Path.Combine(_root, "repo");
        Directory.CreateDirectory(repo);
        if (fileLink)
        {
            File.CreateSymbolicLink(Path.Combine(repo, "a.txt"), Path.Combine(outside, "target.txt"));
            Assert.Equal(RepositoryPathSafety.LinkInPathReason, RepositoryPathSafety.CheckWorkingFile(repo, "a.txt").Reason);
        }
        else
        {
            Directory.CreateSymbolicLink(Path.Combine(repo, "dir"), outside);
            Assert.Equal(RepositoryPathSafety.LinkInPathReason, RepositoryPathSafety.CheckWorkingFile(repo, "dir/target.txt").Reason);
        }
    }

    [Fact]
    public void CheckSaveTarget_AcceptsNewAndExistingFiles()
    {
        var folder = Path.Combine(_root, "target");
        Directory.CreateDirectory(folder);
        var existing = Path.Combine(folder, "old.txt");
        File.WriteAllText(existing, "old");

        var newTarget = RepositoryPathSafety.CheckSaveTarget(Path.Combine(folder, "new.txt"));
        var oldTarget = RepositoryPathSafety.CheckSaveTarget(existing);

        Assert.True(newTarget.IsValid);
        Assert.False(newTarget.Exists);
        Assert.True(oldTarget.IsValid);
        Assert.True(oldTarget.Exists);
        Assert.Equal(3, oldTarget.Identity?.Length);
    }

    [Fact]
    public void CheckSaveTarget_RejectsDirectoryMissingFolderAndRoot()
    {
        var folder = Path.Combine(_root, "target");
        Directory.CreateDirectory(folder);

        Assert.False(RepositoryPathSafety.CheckSaveTarget(folder).IsValid);
        Assert.False(RepositoryPathSafety.CheckSaveTarget(Path.Combine(folder, "missing", "out.txt")).IsValid);
        Assert.False(RepositoryPathSafety.CheckSaveTarget(Path.GetPathRoot(_root)!).IsValid);

        var invalidChar = Path.GetInvalidFileNameChars().FirstOrDefault(character => character is not ('/' or '\\' or '\0'));
        if (invalidChar != default)
        {
            Assert.False(RepositoryPathSafety.CheckSaveTarget(Path.Combine(folder, $"bad{invalidChar}name.txt")).IsValid);
        }
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData(true)]
    [InlineData(false)]
    public void CheckSaveTarget_RejectsALinkTargetOrAncestor(bool targetLink)
    {
        var folder = Path.Combine(_root, "target");
        var outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "outside.txt"), "keep");
        if (targetLink)
        {
            File.CreateSymbolicLink(Path.Combine(folder, "out.txt"), Path.Combine(outside, "outside.txt"));
            Assert.Contains("symbolic link or junction", RepositoryPathSafety.CheckSaveTarget(Path.Combine(folder, "out.txt")).Reason!, StringComparison.Ordinal);
        }
        else
        {
            var link = Path.Combine(_root, "linked");
            Directory.CreateSymbolicLink(link, outside);
            Assert.Equal(RepositoryPathSafety.LinkInPathReason, RepositoryPathSafety.CheckSaveTarget(Path.Combine(link, "out.txt")).Reason);
        }
    }
}
