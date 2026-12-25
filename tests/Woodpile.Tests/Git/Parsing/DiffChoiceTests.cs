using Woodpile.Git.Model;
using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class DiffChoiceTests
{
    [Fact]
    public void ForPath_RenamedFileByOldPath_ReturnsTheRenameDiff()
    {
        // With status.renames=false a rename shows as a deleted old row and an added new row.
        // A diff that carries both paths must resolve for the old row too, not only for the new one.
        DiffFile[] files = [File("old.txt", "new.txt", isRenamed: true)];

        var chosen = DiffChoice.ForPath(files, "old.txt");

        Assert.NotNull(chosen);
        Assert.Equal("new.txt", chosen!.NewPath);
    }

    [Fact]
    public void ForPath_RenamedFileByNewPath_ReturnsTheRenameDiff()
    {
        DiffFile[] files = [File("old.txt", "new.txt", isRenamed: true)];

        var chosen = DiffChoice.ForPath(files, "new.txt");

        Assert.NotNull(chosen);
        Assert.Equal("old.txt", chosen!.OldPath);
    }

    [Fact]
    public void ForPath_CopiedFileBySourcePath_ReturnsOnlyTheSourceDiff()
    {
        DiffFile[] files =
        [
            File("source.txt", "source.txt"),
            File("source.txt", "copy.txt"),
        ];

        var chosen = DiffChoice.ForPath(files, "source.txt");

        Assert.NotNull(chosen);
        Assert.Equal("source.txt", chosen!.NewPath);
        Assert.False(chosen.IsTypeChange);
    }

    [Fact]
    public void ForPath_DeletedFileByItsPath_ReturnsTheDiff()
    {
        DiffFile[] files = [File("old.txt", string.Empty, isDeletedFile: true)];

        Assert.NotNull(DiffChoice.ForPath(files, "old.txt"));
    }

    [Fact]
    public void ForPath_TypeChangeByItsPath_MergesBothParts()
    {
        DiffFile[] files =
        [
            File("item", string.Empty, isDeletedFile: true),
            File(string.Empty, "item"),
        ];

        var chosen = DiffChoice.ForPath(files, "item");

        Assert.NotNull(chosen);
        Assert.Equal("item", chosen!.NewPath);
        Assert.True(chosen.IsTypeChange);
        Assert.False(chosen.IsDeletedFile);
    }

    private static DiffFile File(
        string oldPath,
        string newPath,
        bool isRenamed = false,
        bool isDeletedFile = false) =>
        new(
            oldPath,
            newPath,
            IsBinary: false,
            IsNewFile: oldPath.Length == 0,
            IsDeletedFile: isDeletedFile,
            IsRenamed: isRenamed,
            Hunks:
            [
                new DiffHunk(
                    "@@ -1 +1 @@",
                    [new DiffLine(DiffLineKind.Added, null, 1, "text")]),
            ]);
}
