using Woodpile.App.Controls;

namespace Woodpile.Tests.App;

public sealed class DiffRowLayoutTests
{
    [Fact]
    public void EmptyDiff_HasNoRowsOrHeight()
    {
        var layout = new DiffRowLayout(0, 10);

        Assert.Equal(0, layout.RowCount);
        Assert.Equal(0, layout.TotalHeight);
        Assert.Equal(0, layout.TopOf(0));
        Assert.Equal(-1, layout.RowAt(-1));
        Assert.Equal(-1, layout.RowAt(0));
        Assert.Equal(-1, layout.RowAt(1));
    }

    [Fact]
    public void OneFileWithHeaders_UsesTheirHeights()
    {
        var layout = new DiffRowLayout(8, 10, [(0, 20), (2, 30)]);

        Assert.Equal(110, layout.TotalHeight);
        Assert.Equal(0, layout.TopOf(0));
        Assert.Equal(20, layout.HeightOf(0));
        Assert.Equal(20, layout.TopOf(1));
        Assert.Equal(10, layout.HeightOf(1));
        Assert.Equal(30, layout.TopOf(2));
        Assert.Equal(30, layout.HeightOf(2));
        Assert.Equal(60, layout.TopOf(3));
        Assert.Equal(10, layout.HeightOf(3));
        Assert.Equal(110, layout.TopOf(8));
    }

    [Fact]
    public void SeveralFiles_KeepCumulativeOffsets()
    {
        var layout = new DiffRowLayout(12, 10, [(0, 20), (3, 20), (8, 30)]);

        Assert.Equal(160, layout.TotalHeight);
        Assert.Equal(0, layout.TopOf(0));
        Assert.Equal(20, layout.TopOf(1));
        Assert.Equal(40, layout.TopOf(3));
        Assert.Equal(60, layout.TopOf(4));
        Assert.Equal(100, layout.TopOf(8));
        Assert.Equal(130, layout.TopOf(9));
        Assert.Equal(160, layout.TopOf(12));
    }

    [Fact]
    public void RowAt_FindsEachRowAtItsBoundaries()
    {
        var layout = new DiffRowLayout(8, 10, [(0, 20), (2, 30)]);

        Assert.Equal(-1, layout.RowAt(-0.01));
        Assert.Equal(0, layout.RowAt(0));
        Assert.Equal(0, layout.RowAt(19.99));
        Assert.Equal(1, layout.RowAt(20));
        Assert.Equal(1, layout.RowAt(29.99));
        Assert.Equal(2, layout.RowAt(30));
        Assert.Equal(2, layout.RowAt(59.99));
        Assert.Equal(3, layout.RowAt(60));
        Assert.Equal(7, layout.RowAt(109.99));
        Assert.Equal(-1, layout.RowAt(110));
    }

    [Fact]
    public void RowAt_RoundTripsEveryTop()
    {
        var layout = new DiffRowLayout(40, 13, [(0, 26), (5, 17), (6, 31), (25, 39), (39, 16)]);

        for (var row = 0; row < layout.RowCount; row++)
        {
            Assert.Equal(row, layout.RowAt(layout.TopOf(row)));
            Assert.Equal(row, layout.RowAt(layout.TopOf(row) + (layout.HeightOf(row) / 2)));
        }

        Assert.Equal(layout.TotalHeight, layout.TopOf(layout.RowCount));
        Assert.Equal(-1, layout.RowAt(layout.TotalHeight));
    }

    [Fact]
    public void RowAt_FractionalHeights_KeepExactBoundaries()
    {
        var layout = new DiffRowLayout(30, 13.3, [(0, 21.7), (1, 15.4), (7, 29.1), (8, 16.6), (20, 37.3), (29, 14.2)]);

        Assert.Equal(-1, layout.RowAt(-0.01));
        Assert.Equal(-1, layout.RowAt(layout.TotalHeight));
        for (var row = 0; row < layout.RowCount; row++)
        {
            Assert.Equal(row, layout.RowAt(layout.TopOf(row)));
            Assert.Equal(row, layout.RowAt(layout.TopOf(row) + (layout.HeightOf(row) / 2)));
        }
    }
}
