using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class LayoutLimitsTests
{
    [Theory]
    [InlineData(112, 28, 140)]
    [InlineData(0, 28, 28)]
    [InlineData(95, 18.67, 113.67)]
    [InlineData(140, 56, 196)]
    public void HistoryMinHeightFor_AddsOneRowToTheChrome(double chrome, double rowHeight, double expected) =>
        Assert.Equal(expected, LayoutLimits.HistoryMinHeightFor(chrome, rowHeight), precision: 2);

    [Fact]
    public void HistoryMinHeightFor_GrowsWithTheRowHeight() =>
        Assert.Equal(
            LayoutLimits.HistoryMinHeightFor(112, 28) + 28,
            LayoutLimits.HistoryMinHeightFor(112, 56));

    [Fact]
    public void HistoryMinVisibleRows_IsOne() =>
        Assert.Equal(1, LayoutLimits.HistoryMinVisibleRows);
}
