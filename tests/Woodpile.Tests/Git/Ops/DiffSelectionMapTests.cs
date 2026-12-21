using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.Git.Ops;

public sealed class DiffSelectionMapTests
{
    [Fact]
    public void Flatten_preservesHunkAndLineOrder()
    {
        var header = new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -1,2 +1,2 @@");
        var context = new DiffLine(DiffLineKind.Context, 1, 1, "one");
        var removed = new DiffLine(DiffLineKind.Removed, 2, null, "two");
        var added = new DiffLine(DiffLineKind.Added, null, 2, "TWO");
        var file = new DiffFile(
            "file.txt",
            "file.txt",
            IsBinary: false,
            IsNewFile: false,
            IsDeletedFile: false,
            IsRenamed: false,
            [
                new DiffHunk("@@ -1,2 +1,2 @@", [header, context, removed, added]),
                new DiffHunk("@@ -10,1 +10,1 @@", [new DiffLine(DiffLineKind.Context, 10, 10, "ten")]),
            ]);

        var (lines, map) = DiffSelectionMap.Flatten(file);

        Assert.Equal([header, context, removed, added, file.Hunks[1].Lines[0]], lines);
        Assert.Equal([(0, 0), (0, 1), (0, 2), (0, 3), (1, 0)], map);
    }

    [Fact]
    public void ToHunkGroups_ignoresContextAndHeaders()
    {
        var file = CreateFileWithTwoHunks();

        var groups = DiffSelectionMap.ToHunkGroups(
            DiffSelectionMap.Flatten(file).Map,
            [0, 1],
            file);

        Assert.Empty(groups);
    }

    [Fact]
    public void ToHunkGroups_returnsBothHunksInDescendingOrder()
    {
        var file = CreateFileWithTwoHunks();
        var (_, map) = DiffSelectionMap.Flatten(file);

        var groups = DiffSelectionMap.ToHunkGroups(map, [2, 5], file);

        Assert.Equal(2, groups.Count);
        Assert.Equal(1, groups[0].HunkIndex);
        Assert.Equal(0, groups[1].HunkIndex);
        Assert.Equal([1], groups[0].LineIndexes);
        Assert.Equal([2], groups[1].LineIndexes);
    }

    [Fact]
    public void ToHunkGroups_selectsOnlyTheAddedLineOfARemovedAddedPair()
    {
        var removed = new DiffLine(DiffLineKind.Removed, 2, null, "old");
        var added = new DiffLine(DiffLineKind.Added, null, 2, "new");
        var file = new DiffFile(
            "file.txt",
            "file.txt",
            IsBinary: false,
            IsNewFile: false,
            IsDeletedFile: false,
            IsRenamed: false,
            [new DiffHunk("@@ -1,2 +1,2 @@", [new DiffLine(DiffLineKind.Context, 1, 1, "one"), removed, added])]);

        var groups = DiffSelectionMap.ToHunkGroups(DiffSelectionMap.Flatten(file).Map, [2], file);

        var group = Assert.Single(groups);
        Assert.Equal(0, group.HunkIndex);
        Assert.Equal([2], group.LineIndexes);
    }

    private static DiffFile CreateFileWithTwoHunks() =>
        new(
            "file.txt",
            "file.txt",
            IsBinary: false,
            IsNewFile: false,
            IsDeletedFile: false,
            IsRenamed: false,
            [
                new DiffHunk(
                    "@@ -1,2 +1,2 @@",
                    [
                        new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -1,2 +1,2 @@"),
                        new DiffLine(DiffLineKind.Context, 1, 1, "one"),
                        new DiffLine(DiffLineKind.Added, null, 2, "two"),
                        new DiffLine(DiffLineKind.Context, 3, 3, "three"),
                    ]),
                new DiffHunk(
                    "@@ -10,2 +10,2 @@",
                    [
                        new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -10,2 +10,2 @@"),
                        new DiffLine(DiffLineKind.Removed, 10, null, "ten"),
                        new DiffLine(DiffLineKind.Added, null, 10, "TEN"),
                        new DiffLine(DiffLineKind.Context, 11, 11, "eleven"),
                    ]),
            ]);
}
