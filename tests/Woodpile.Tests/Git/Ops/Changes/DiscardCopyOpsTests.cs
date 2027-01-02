using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

public sealed class DiscardCopyOpsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("woodpile-copies-").FullName;

    private string GitDir => Path.Combine(_root, ".git");

    private string FilePath => Path.Combine(_root, "d", "a.txt");

    public DiscardCopyOpsTests()
    {
        Directory.CreateDirectory(GitDir);
        Directory.CreateDirectory(Path.Combine(_root, "d"));
        File.WriteAllText(FilePath, "work");
    }

    public void Dispose() => TestDirectory.Delete(_root);

    [Fact]
    public void CopyOfARunningDiscard_IsNotListed()
    {
        using var running = WorktreeFileCopy.Create(FilePath, GitDir, "d/a.txt");

        Assert.Empty(DiscardCopyOps.Read(GitDir));
    }

    [Fact]
    public void CopyThatStayed_IsListedWithItsPath()
    {
        var copy = Leave();

        Assert.Equal("d/a.txt", copy.RelativePath);
        Assert.False(copy.IsLink);
        Assert.Equal("work", File.ReadAllText(copy.CopyPath));
        Assert.Equal(DiscardCopyState.Same, DiscardCopyOps.ReadState(_root, copy));
    }

    [Fact]
    public void GoodDiscard_LeavesNothingInTheGitFolder()
    {
        using (var copy = WorktreeFileCopy.Create(FilePath, GitDir, "d/a.txt"))
        {
            copy.Delete();
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(GitDir));
    }

    [Fact]
    public void Restore_MissingFile_WritesItBackAndKeepsTheCopy()
    {
        var copy = Leave();
        Directory.Delete(Path.Combine(_root, "d"), recursive: true);

        Assert.Equal(DiscardCopyState.Missing, DiscardCopyOps.ReadState(_root, copy));
        Assert.Equal("d/a.txt", DiscardCopyOps.Restore(_root, copy));

        Assert.Equal("work", File.ReadAllText(FilePath));
        Assert.True(File.Exists(copy.CopyPath));
    }

    [Fact]
    public void Restore_ChangedFile_NeverWritesOverIt()
    {
        var copy = Leave();
        File.WriteAllText(FilePath, "newer");

        Assert.Equal(DiscardCopyState.Different, DiscardCopyOps.ReadState(_root, copy));
        Assert.Equal("d/a (restored).txt", DiscardCopyOps.Restore(_root, copy));
        Assert.Equal("d/a (restored 2).txt", DiscardCopyOps.Restore(_root, copy));

        Assert.Equal("newer", File.ReadAllText(FilePath));
        Assert.Equal("work", File.ReadAllText(Path.Combine(_root, "d", "a (restored).txt")));
    }

    [Fact]
    public void Restore_FileWhereTheFolderWas_ChangesNothing()
    {
        var copy = Leave();
        Directory.Delete(Path.Combine(_root, "d"), recursive: true);
        File.WriteAllText(Path.Combine(_root, "d"), "in the way");

        Assert.Throws<InvalidOperationException>(() => DiscardCopyOps.Restore(_root, copy));

        Assert.Equal("in the way", File.ReadAllText(Path.Combine(_root, "d")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("../outside.txt")]
    [InlineData(".git/config")]
    public void CopyWithNoSafePath_GoesToTheRepositoryFolder(string? note)
    {
        var folder = Directory.CreateDirectory(Path.Combine(GitDir, "woodpile-discard-old")).FullName;
        File.WriteAllText(Path.Combine(folder, "a.txt"), "old");
        if (note is not null)
        {
            File.WriteAllText(folder + ".path", "file\n" + note);
        }

        var copy = Assert.Single(DiscardCopyOps.Read(GitDir));

        Assert.Null(copy.RelativePath);
        Assert.Equal(DiscardCopyState.Unknown, DiscardCopyOps.ReadState(_root, copy));
        Assert.Equal("a.txt", DiscardCopyOps.Restore(_root, copy));
        Assert.Equal("old", File.ReadAllText(Path.Combine(_root, "a.txt")));
    }

    // Each of these is another place on Windows than its text says, or no file at all.
    [Theory]
    [InlineData("a/D:/outside/evil.txt")]
    [InlineData(".git./hooks/pre-commit")]
    [InlineData(".git /config")]
    [InlineData(".git::$INDEX_ALLOCATION/hooks/pre-rebase")]
    [InlineData("git~1/hooks/pre-commit")]
    [InlineData("GIT~1/config")]
    [InlineData("a.txt:ads")]
    [InlineData("NUL")]
    [InlineData("a/nul/b.txt")]
    [InlineData("a\0b")]
    public void WindowsPathToAnotherPlace_GoesToTheRepositoryFolder(string note)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var folder = Directory.CreateDirectory(Path.Combine(GitDir, "woodpile-discard-bad")).FullName;
        File.WriteAllText(Path.Combine(folder, "a.txt"), "old");
        File.WriteAllText(folder + ".path", "file\n" + note);
        File.WriteAllText(Path.Combine(_root, "a.txt"), "current");

        var copy = Assert.Single(DiscardCopyOps.Read(GitDir));

        Assert.Null(copy.RelativePath);
        Assert.Equal(DiscardCopyState.Unknown, DiscardCopyOps.ReadState(_root, copy));
        Assert.Equal("a (restored).txt", DiscardCopyOps.Restore(_root, copy));
        Assert.Equal("old", File.ReadAllText(Path.Combine(_root, "a (restored).txt")));
        Assert.Equal("current", File.ReadAllText(Path.Combine(_root, "a.txt")));
    }

    [Fact]
    public void ReadState_PathThatCannotBeRead_IsUnknown()
    {
        var copy = Leave() with { RelativePath = "a\0b" };

        Assert.Equal(DiscardCopyState.Unknown, DiscardCopyOps.ReadState(_root, copy));
    }

    [Fact]
    public void Delete_MovesTheCopyToTheBinAndCleansTheGitFolder()
    {
        var copy = Leave();

        DiscardCopyOps.Delete(copy, new FakeBin());

        Assert.Empty(Directory.EnumerateFileSystemEntries(GitDir));
        Assert.Equal("work", File.ReadAllText(FilePath));
    }

    private DiscardCopy Leave()
    {
        using (WorktreeFileCopy.Create(FilePath, GitDir, "d/a.txt"))
        {
        }

        return Assert.Single(DiscardCopyOps.Read(GitDir));
    }
}
