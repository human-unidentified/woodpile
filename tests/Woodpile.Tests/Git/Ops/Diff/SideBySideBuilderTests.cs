using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.Git.Ops;

public sealed class SideBySideBuilderTests
{
    [Fact]
    public void Build_Message_IsShownOnce()
    {
        var message = new DiffLine(DiffLineKind.Message, null, null, "No diff");

        var row = Assert.Single(SideBySideBuilder.Build([message]));

        Assert.True(row.Left is null || row.Right is null);
    }

    [Fact]
    public void Build_OnlyAddition_PutsAddedLinesOnRight()
    {
        var added1 = new DiffLine(DiffLineKind.Added, null, 1, "one");
        var added2 = new DiffLine(DiffLineKind.Added, null, 2, "two");

        var rows = SideBySideBuilder.Build([added1, added2]);

        Assert.Equal(2, rows.Count);
        Assert.Equal(new SideBySideRow(null, added1), rows[0]);
        Assert.Equal(new SideBySideRow(null, added2), rows[1]);
    }

    [Fact]
    public void Build_OnlyRemoval_PutsRemovedLinesOnLeft()
    {
        var removed1 = new DiffLine(DiffLineKind.Removed, 1, null, "one");
        var removed2 = new DiffLine(DiffLineKind.Removed, 2, null, "two");

        var rows = SideBySideBuilder.Build([removed1, removed2]);

        Assert.Equal(2, rows.Count);
        Assert.Equal(new SideBySideRow(removed1, null), rows[0]);
        Assert.Equal(new SideBySideRow(removed2, null), rows[1]);
    }

    [Fact]
    public void Build_ReplacementTwoWithThree_PairsLinesAndLeavesExtraAddedOnRight()
    {
        var removed1 = new DiffLine(DiffLineKind.Removed, 1, null, "old one");
        var removed2 = new DiffLine(DiffLineKind.Removed, 2, null, "old two");
        var added1 = new DiffLine(DiffLineKind.Added, null, 1, "new one");
        var added2 = new DiffLine(DiffLineKind.Added, null, 2, "new two");
        var added3 = new DiffLine(DiffLineKind.Added, null, 3, "new three");

        var rows = SideBySideBuilder.Build([removed1, removed2, added1, added2, added3]);

        Assert.Equal(3, rows.Count);
        Assert.Equal(new SideBySideRow(removed1, added1), rows[0]);
        Assert.Equal(new SideBySideRow(removed2, added2), rows[1]);
        Assert.Equal(new SideBySideRow(null, added3), rows[2]);
    }

    [Fact]
    public void Build_TwoHunks_KeepsHeadersAndContextAndPairsChanges()
    {
        var header1 = new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -1,2 +1,2 @@");
        var context1 = new DiffLine(DiffLineKind.Context, 1, 1, "same");
        var removed = new DiffLine(DiffLineKind.Removed, 2, null, "old");
        var added = new DiffLine(DiffLineKind.Added, null, 2, "new");
        var header2 = new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -10,2 +10,3 @@");
        var context2 = new DiffLine(DiffLineKind.Context, 10, 10, "same two");
        var extra = new DiffLine(DiffLineKind.Added, null, 11, "extra");

        var rows = SideBySideBuilder.Build([
            header1,
            context1,
            removed,
            added,
            header2,
            context2,
            extra,
        ]);

        Assert.Equal(6, rows.Count);
        Assert.Equal(new SideBySideRow(header1, null), rows[0]);
        Assert.Same(context1, rows[1].Left);
        Assert.Same(context1, rows[1].Right);
        Assert.Equal(new SideBySideRow(removed, added), rows[2]);
        Assert.Equal(new SideBySideRow(header2, null), rows[3]);
        Assert.Equal(new SideBySideRow(context2, context2), rows[4]);
        Assert.Equal(new SideBySideRow(null, extra), rows[5]);
    }
}
