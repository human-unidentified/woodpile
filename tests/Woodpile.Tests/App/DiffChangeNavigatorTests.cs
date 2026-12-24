using Woodpile.App.Controls;

namespace Woodpile.Tests.App;

public sealed class DiffChangeNavigatorTests
{
    private const double RowHeight = 10;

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
        Assert.False(navigator.CanMove(-1, 0, 800, RowHeight));

        Assert.Equal(0, navigator.Move(1, 0, 800, RowHeight));
        Assert.Equal((1, 2), navigator.Current);
        Assert.False(navigator.CanMove(-1, 0, 800, RowHeight));
        Assert.Equal(370, navigator.Move(1, 0, 800, RowHeight));
        Assert.Equal(800, navigator.Move(1, 370, 800, RowHeight));
        Assert.False(navigator.CanMove(1, 800, 800, RowHeight));
        Assert.Null(navigator.Move(1, 800, 800, RowHeight));
        Assert.Equal(370, navigator.Move(-1, 800, 800, RowHeight));
    }

    [Fact]
    public void WholeDiffOnScreen_StillGoesGroupByGroup()
    {
        var navigator = Create();

        for (var group = 0; group < 3; group++)
        {
            Assert.Equal(0, navigator.Move(1, 0, 0, RowHeight));
        }

        Assert.Equal((98, 1), navigator.Current);
        Assert.False(navigator.CanMove(1, 0, 0, RowHeight));
        Assert.True(navigator.CanMove(-1, 0, 0, RowHeight));
    }

    [Fact]
    public void ScrollOfTheUser_StartsFromTheRowsOnScreen()
    {
        var navigator = Create();
        navigator.Move(1, 0, 800, RowHeight);

        navigator.Scrolled(500);

        Assert.Null(navigator.Current);
        Assert.Equal(370, navigator.Move(-1, 500, 800, RowHeight));
        navigator.Scrolled(200);
        Assert.Equal(370, navigator.Move(1, 200, 800, RowHeight));
    }

    [Fact]
    public void DiffWithoutChanges_HasNowhereToGo()
    {
        var navigator = new DiffChangeNavigator();
        navigator.Reset(5, _ => false);

        Assert.False(navigator.CanMove(1, 0, 0, RowHeight));
        Assert.False(navigator.CanMove(-1, 0, 0, RowHeight));
    }
}
