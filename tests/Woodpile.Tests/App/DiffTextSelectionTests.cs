using Woodpile.App.Controls;

namespace Woodpile.Tests.App;

public sealed class DiffTextSelectionTests
{
    private static readonly string[] Rows = ["alpha beta", "", "gamma", "delta"];

    private static string? TextAt(int row) => Rows[row];

    [Theory]
    [InlineData(104.0, 104.0, 8.0, 10, 0)]
    [InlineData(107.0, 104.0, 8.0, 10, 0)]
    [InlineData(109.0, 104.0, 8.0, 10, 1)]
    [InlineData(200.0, 104.0, 8.0, 10, 10)]
    [InlineData(50.0, 104.0, 8.0, 10, 0)]
    public void ColumnAt_roundsToTheNearestCharacterEdge(double x, double left, double width, int length, int expected)
    {
        Assert.Equal(expected, DiffTextSelection.ColumnAt(x, left, width, length));
    }

    [Theory]
    [InlineData("abcd", 100.0, 0)]
    [InlineData("abcd", 103.0, 0)]
    [InlineData("abcd", 105.0, 1)]
    [InlineData("abcd", 132.0, 4)]
    [InlineData("abcd", 500.0, 4)]
    [InlineData("abcd", 50.0, 0)]
    [InlineData("", 120.0, 0)]
    public void IndexAt_mapsThePointerToTheNearestCharacterEdge(string text, double x, int expected)
    {
        Assert.Equal(expected, DiffTextSelection.IndexAt(text, x, 100.0, 8.0));
    }

    [Theory]
    [InlineData(16.0, 0)]
    [InlineData(26.0, 1)]
    [InlineData(37.0, 2)]
    public void IndexAt_countsATabAsFourColumns(double x, int expected)
    {
        Assert.Equal(expected, DiffTextSelection.IndexAt("\tab", x, 0.0, 8.0));
    }

    [Fact]
    public void IndexAt_neverReturnsTheMiddleOfASurrogatePair()
    {
        Assert.Equal(1, DiffTextSelection.IndexAt("a\U0001F600b", 16.0, 0.0, 8.0));
    }

    [Theory]
    [InlineData(0.0, DiffSide.Left)]
    [InlineData(499.0, DiffSide.Left)]
    [InlineData(500.0, DiffSide.Right)]
    [InlineData(999.0, DiffSide.Right)]
    public void SideAt_splitsTheViewInTwoHalves(double x, DiffSide expected)
    {
        Assert.Equal(expected, DiffTextSelection.SideAt(x, 1001.0));
    }

    [Theory]
    [InlineData(DiffSide.Left, true, false, 64.0)]
    [InlineData(DiffSide.Right, true, false, 564.0)]
    [InlineData(DiffSide.Right, true, true, 64.0)]
    [InlineData(DiffSide.Left, false, false, 104.0)]
    [InlineData(DiffSide.Right, false, false, 104.0)]
    public void TextOrigin_PlacesEachSideAndAFullWidthRow(DiffSide side, bool sideBySide, bool fullWidthRow, double expected)
    {
        Assert.Equal(
            expected,
            DiffSideLayout.TextOrigin(side, sideBySide, fullWidthRow, 1001.0, textLeft: 104.0, sideTextLeft: 64.0));
    }

    [Theory]
    [InlineData(DiffSide.Left, false, "left")]
    [InlineData(DiffSide.Right, false, "right")]
    [InlineData(DiffSide.Right, true, "left")]
    [InlineData(null, false, "left")]
    public void PickLine_UsesTheLeftSideForAFullWidthOrCommonRow(DiffSide? side, bool fullWidthRow, string expected)
    {
        Assert.Equal(expected, DiffSideLayout.PickLine(side, fullWidthRow, "left", "right"));
    }

    [Theory]
    [InlineData(DiffSide.Left)]
    [InlineData(DiffSide.Right)]
    public void InvalidSide_IsRejectedEverywhere(DiffSide valid)
    {
        var invalid = (DiffSide)99;
        var selection = new DiffTextSelection();
        var position = new DiffTextPosition(0, 0);

        Assert.Equal(valid, DiffSideLayout.EnsureValid(valid));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiffSideLayout.EnsureValid(invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiffSideLayout.TextOrigin(invalid, true, false, 1000, 104, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiffSideLayout.PickLine(invalid, false, "left", "right"));
        Assert.Throws<ArgumentOutOfRangeException>(() => selection.Begin(invalid, position));
        Assert.Throws<ArgumentOutOfRangeException>(() => selection.Set(invalid, position, position));
        Assert.Throws<ArgumentOutOfRangeException>(() => selection.SelectAll(invalid, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => selection.SelectAll(invalid, 0));
    }

    [Fact]
    public void CharAt_returnsTheCharacterUnderThePointer()
    {
        Assert.Equal(1, DiffTextSelection.CharAt(115.0, 104.0, 8.0, 10));
        Assert.Equal(9, DiffTextSelection.CharAt(500.0, 104.0, 8.0, 10));
        Assert.Equal(0, DiffTextSelection.CharAt(110.0, 104.0, 8.0, 0));
    }

    [Theory]
    [InlineData("foo_bar = 1;", 2, 0, 7)]
    [InlineData("foo_bar = 1;", 7, 7, 8)]
    [InlineData("foo_bar = 1;", 8, 8, 9)]
    [InlineData("a  b", 1, 1, 3)]
    [InlineData("", 0, 0, 0)]
    public void WordRange_selectsOneRunOfTheSameKind(string text, int index, int start, int end)
    {
        Assert.Equal((start, end), DiffTextSelection.WordRange(text, index));
    }

    [Fact]
    public void BuildText_cutsFirstAndLastRowAndKeepsMiddleRows()
    {
        var selection = new DiffTextSelection();
        selection.Begin(DiffSide.Left, new DiffTextPosition(0, 6));
        selection.Extend(new DiffTextPosition(3, 2));

        Assert.Equal("beta\n\ngamma\nde", selection.BuildText(Rows.Length, TextAt));
    }

    [Fact]
    public void BuildText_worksWhenTheDragGoesUpwards()
    {
        var selection = new DiffTextSelection();
        selection.Begin(DiffSide.Left, new DiffTextPosition(2, 3));
        selection.Extend(new DiffTextPosition(0, 6));

        Assert.Equal("beta\n\ngam", selection.BuildText(Rows.Length, TextAt));
    }

    [Fact]
    public void BuildText_isEmptyWhenAnchorEqualsCaret()
    {
        var selection = new DiffTextSelection();
        selection.Begin(DiffSide.Left, new DiffTextPosition(1, 0));

        Assert.True(selection.IsEmpty);
        Assert.Equal(string.Empty, selection.BuildText(Rows.Length, TextAt));
    }

    [Fact]
    public void BuildText_skipsRowsWithoutTextOnTheSelectedSide()
    {
        string?[] sideRows = ["one", null, "three"];
        var selection = new DiffTextSelection();
        selection.SelectAll(DiffSide.Right, sideRows.Length);

        Assert.Equal("one\nthree", selection.BuildText(sideRows.Length, row => sideRows[row]));
    }

    [Theory]
    [InlineData(DiffSide.Left, "l0\nl1")]
    [InlineData(DiffSide.Right, "r0\nr2")]
    public void BuildText_readsOnlyTheSideWhereTheDragStarted(DiffSide side, string expected)
    {
        string?[] left = ["l0", "l1", null];
        string?[] right = ["r0", null, "r2"];
        var selection = new DiffTextSelection();
        selection.Begin(side, new DiffTextPosition(0, 0));
        selection.Extend(new DiffTextPosition(2, 2));

        Assert.Equal(expected, selection.BuildText(3, row => (selection.Side == DiffSide.Left ? left : right)[row]));
    }

    [Fact]
    public void Tabs_mapBetweenDisplayColumnsAndSourceIndexes()
    {
        const string text = "\tab\tc";

        Assert.Equal("    ab  c", DiffTextSelection.ExpandTabs(text));
        Assert.Equal(4, DiffTextSelection.DisplayColumn(text, 1));
        Assert.Equal(8, DiffTextSelection.DisplayColumn(text, 4));
        Assert.Equal(0, DiffTextSelection.ColumnToIndex(text, 1));
        Assert.Equal(1, DiffTextSelection.ColumnToIndex(text, 3));
        Assert.Equal(2, DiffTextSelection.ColumnToIndex(text, 5));
        Assert.Equal(4, DiffTextSelection.ColumnToIndex(text, 8));
        Assert.Equal(5, DiffTextSelection.ColumnToIndex(text, 99));
        Assert.Equal(0, DiffTextSelection.CharIndexAtColumn(text, 3));
        Assert.Equal(1, DiffTextSelection.CharIndexAtColumn(text, 4));
        Assert.Equal(3, DiffTextSelection.CharIndexAtColumn(text, 7));
    }

    [Fact]
    public void BuildText_keepsRealTabs()
    {
        string[] rows = ["\tindent", "a\tb"];
        var selection = new DiffTextSelection();
        selection.Set(DiffSide.Left, new DiffTextPosition(0, 0), new DiffTextPosition(1, 3));

        Assert.Equal("\tindent\na\tb", selection.BuildText(rows.Length, row => rows[row]));
    }

    [Fact]
    public void BuildText_dropsTrailingCarriageReturn()
    {
        string[] rows = ["one\r", "two\r"];
        var selection = new DiffTextSelection();
        selection.SelectAll(DiffSide.Left, rows.Length);

        Assert.Equal("one\ntwo", selection.BuildText(rows.Length, row => rows[row]));
    }

    [Fact]
    public void BuildText_doesNotCutASurrogatePair()
    {
        string[] rows = ["a\U0001F600b"];
        var selection = new DiffTextSelection();
        selection.Set(DiffSide.Left, new DiffTextPosition(0, 0), new DiffTextPosition(0, 2));

        Assert.Equal("a", selection.BuildText(rows.Length, row => rows[row]));
    }

    [Fact]
    public void Covers_isTrueOnlyInsideTheRowRange()
    {
        var selection = new DiffTextSelection();
        selection.Set(DiffSide.Left, new DiffTextPosition(3, 1), new DiffTextPosition(1, 0));

        Assert.False(selection.Covers(0));
        Assert.True(selection.Covers(2));
        Assert.False(selection.Covers(4));
    }

    [Fact]
    public void SelectAll_coversEveryRow()
    {
        var selection = new DiffTextSelection();
        selection.SelectAll(DiffSide.Left, Rows.Length);

        Assert.Equal("alpha beta\n\ngamma\ndelta", selection.BuildText(Rows.Length, TextAt));
    }

    [Fact]
    public void Clear_removesTheSelection()
    {
        var selection = new DiffTextSelection();
        selection.SelectAll(DiffSide.Left, Rows.Length);
        selection.Clear();

        Assert.True(selection.IsEmpty);
        Assert.Null(selection.RowRange(0, 5));
    }

    [Fact]
    public void RowRange_clampsColumnsToTheRowLength()
    {
        var selection = new DiffTextSelection();
        selection.Set(DiffSide.Left, new DiffTextPosition(0, 3), new DiffTextPosition(1, 99));

        Assert.Equal((3, 10), selection.RowRange(0, 10));
        Assert.Equal((0, 4), selection.RowRange(1, 4));
        Assert.Null(selection.RowRange(2, 4));
        Assert.True(selection.ContinuesAfter(0));
        Assert.False(selection.ContinuesAfter(1));
    }

    [Theory]
    [InlineData("abc", 2, 2)]
    [InlineData("\tb", 1, 4)]
    [InlineData("a\tb", 2, 4)]
    [InlineData("a\rb\t", 3, 2)]
    [InlineData("ab", 9, 2)]
    public void DrawnLength_CountsTabsAsSpaces_AndNoCarriageReturn(string text, int index, int drawn)
    {
        Assert.Equal(drawn, DiffTextSelection.DrawnLength(text, 0, index, 0));
        Assert.Equal(DiffTextSelection.ExpandTabs(text.Replace("\r", "", StringComparison.Ordinal)).Length,
            DiffTextSelection.DrawnLength(text, 0, text.Length, 0));
    }
}
