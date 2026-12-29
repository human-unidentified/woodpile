using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class HistoryRevealTests
{
    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, true)]
    public void NeedsLoad_WhenAMissingCommitCanBeInOtherRows(
        bool foundInList,
        bool showAllBranches,
        bool isLoading,
        bool expected)
    {
        Assert.Equal(expected, HistoryReveal.NeedsLoad(foundInList, showAllBranches, isLoading));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void NeedsLoad_AForcedRevealLoadsWhenTheCommitIsAbsent(bool showAllBranches, bool isLoading)
    {
        Assert.True(HistoryReveal.NeedsLoad(false, showAllBranches, isLoading, force: true));
    }

    // 1000 rows of 20 px. The list shows 10 rows from row 100.
    [Theory]
    [InlineData(100, 2000)]
    [InlineData(105, 2000)]
    [InlineData(109, 2000)]
    [InlineData(99, 1890)]
    [InlineData(110, 2110)]
    [InlineData(700, 13910)]
    [InlineData(0, 0)]
    [InlineData(3, 0)]
    [InlineData(998, 19800)]
    [InlineData(999, 19800)]
    public void OffsetToShow_MovesOnlyARowOutOfViewAndPutsItInTheMiddle(int row, double expected) =>
        Assert.Equal(expected, HistoryReveal.OffsetToShow(2000, (row * 20) - 2000, 20, 200, 20000));

    [Theory]
    [InlineData(-5, 1905)]
    [InlineData(185, 2095)]
    public void OffsetToShow_MovesARowThatIsCut(double rowTop, double expected) =>
        Assert.Equal(expected, HistoryReveal.OffsetToShow(2000, rowTop, 20, 200, 20000));

    [Fact]
    public void OffsetToShow_ShowsTheTopOfARowThatIsHigherThanTheList() =>
        Assert.Equal(2040, HistoryReveal.OffsetToShow(2000, 40, 48, 30, 20000));
}
