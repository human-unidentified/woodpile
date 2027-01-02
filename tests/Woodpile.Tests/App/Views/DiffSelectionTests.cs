using Woodpile.App.Controls;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class DiffSelectionTests
{
    [Fact]
    public void BuildCopyText_usesDiffPrefixesAndKeepsHeaders()
    {
        var lines = new List<DiffLine>
        {
            new(DiffLineKind.HunkHeader, null, null, "@@ -1 +1 @@"),
            new(DiffLineKind.Context, 1, 1, "same"),
            new(DiffLineKind.Removed, 2, null, "old\r"),
            new(DiffLineKind.Added, null, 2, "new"),
        };

        var text = DiffSelection.BuildCopyText(lines, [0, 1, 2, 3]);

        Assert.Equal("@@ -1 +1 @@\n same\n-old\n+new", text);
    }

    [Fact]
    public void BuildCopyText_LeavesTheFileHeadersOut()
    {
        DiffLine[] lines =
        [
            new(DiffLineKind.Context, 1, 1, "one"),
            new(DiffLineKind.FileHeader, null, null, "a.txt"),
            new(DiffLineKind.Added, null, 1, "two"),
        ];

        Assert.Equal(" one\n+two", DiffSelection.BuildCopyText(lines, [0, 1, 2]));
    }

    [Fact]
    public void SetRange_selectsTheInclusiveRange()
    {
        var selection = new DiffSelection();
        selection.SetRange(2, 4);

        Assert.Equal([2, 3, 4], selection.Indexes);
        Assert.Equal(2, selection.Anchor);
        Assert.Equal(4, selection.Caret);
    }

    [Fact]
    public void Toggle_addsAndRemovesOneLine()
    {
        var selection = new DiffSelection();
        selection.SetSingle(1);
        selection.Toggle(3);
        Assert.Equal([1, 3], selection.Indexes);

        selection.Toggle(1);
        Assert.Equal([3], selection.Indexes);
        Assert.Equal(1, selection.Anchor);
        Assert.Equal(1, selection.Caret);
    }
}
