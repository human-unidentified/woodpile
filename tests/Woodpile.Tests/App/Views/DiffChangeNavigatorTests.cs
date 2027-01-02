using Woodpile.App.Controls;

namespace Woodpile.Tests.App;

public sealed class DiffChangeNavigatorTests
{
    private const double RowHeight = 10;
    private static readonly DiffRowLayout Layout = new(100, RowHeight);

    // Three groups in 100 rows: rows 1-2, row 40 and row 98.
    private static DiffChangeNavigator Create()
    {
        var navigator = new DiffChangeNavigator();
        navigator.Reset(100, row => row is 1 or 2 or 40 or 98);
        return navigator;
    }

    [Fact]
    public void Arrows_GoThroughTheGroups_AndStopAtBothEnds()
    {
        var navigator = Create();
        Assert.False(navigator.CanMove(-1, 0, 800, Layout));

        Assert.Equal(0, navigator.Move(1, 0, 800, Layout));
        Assert.Equal((1, 2), navigator.Current);
        Assert.False(navigator.CanMove(-1, 0, 800, Layout));
        Assert.Equal(370, navigator.Move(1, 0, 800, Layout));
        Assert.Equal(800, navigator.Move(1, 370, 800, Layout));
        Assert.False(navigator.CanMove(1, 800, 800, Layout));
        Assert.Null(navigator.Move(1, 800, 800, Layout));
        Assert.Equal(370, navigator.Move(-1, 800, 800, Layout));
    }

    [Fact]
    public void WholeDiffOnScreen_StillGoesGroupByGroup()
    {
        var navigator = Create();

        for (var group = 0; group < 3; group++)
        {
            Assert.Equal(0, navigator.Move(1, 0, 0, Layout));
        }

        Assert.Equal((98, 1), navigator.Current);
        Assert.False(navigator.CanMove(1, 0, 0, Layout));
        Assert.True(navigator.CanMove(-1, 0, 0, Layout));
    }

    [Fact]
    public void ScrollOfTheUser_StartsFromTheRowsOnScreen()
    {
        var navigator = Create();
        navigator.Move(1, 0, 800, Layout);

        navigator.Scrolled(500);

        Assert.Null(navigator.Current);
        Assert.Equal(370, navigator.Move(-1, 500, 800, Layout));
        navigator.Scrolled(200);
        Assert.Equal(370, navigator.Move(1, 200, 800, Layout));
    }

    [Fact]
    public void DiffWithoutChanges_HasNowhereToGo()
    {
        var navigator = new DiffChangeNavigator();
        navigator.Reset(5, _ => false);

        Assert.False(navigator.CanMove(1, 0, 0, Layout));
        Assert.False(navigator.CanMove(-1, 0, 0, Layout));
    }

    [Fact]
    public void OffsetOfGroup_UsesTheLayout()
    {
        var layout = new DiffRowLayout(100, RowHeight, [(45, 30)]);
        var navigator = Create();

        Assert.Equal(370, navigator.Move(1, 300, 1000, layout));
        Assert.Equal(970, navigator.Move(1, 370, 1000, layout));
    }

    [Fact]
    public void Reanchor_KeepsTheCurrentGroupAtItsNewOffset()
    {
        var navigator = Create();
        navigator.Move(1, 0, 800, Layout);
        navigator.Move(1, 0, 800, Layout);
        Assert.Equal((40, 1), navigator.Current);

        var compact = new DiffRowLayout(100, 8);
        navigator.Reanchor(640, compact);
        Assert.Equal(40, navigator.CurrentStartRow);
        Assert.Equal(296, navigator.OffsetForCurrent(640, compact));

        navigator.Scrolled(296);
        Assert.Equal((40, 1), navigator.Current);
        navigator.AcknowledgeScroll(300);
        navigator.Scrolled(300);
        Assert.Equal((40, 1), navigator.Current);
        navigator.Scrolled(400);
        Assert.Null(navigator.Current);
    }
}
