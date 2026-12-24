using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class DiffHeaderFitTests
{
    [Theory]
    [InlineData(12, 12)]
    [InlineData(16, 12)]
    public void Wraps_GrowingHeaderWidth_ChangesOnlyOnce(double fontSize, double sidePadding)
    {
        var results = Enumerable.Range(0, 2000).Select(width => DiffHeaderFit.Wraps(width, fontSize, sidePadding, 300)).ToList();

        Assert.True(results[0]);
        Assert.False(results[^1]);
        Assert.Single(results.Zip(results.Skip(1)), pair => pair.First != pair.Second);
    }

    [Theory]
    [InlineData(400, 1)]
    [InlineData(316, 1)]
    [InlineData(315, 2)]
    [InlineData(100, 3)]
    public void Lines_CountsTheRowsOfTheButtons(double rowWidth, int expected)
    {
        Assert.Equal(expected, DiffHeaderFit.Lines([100, 100, 100], 8, rowWidth));
    }

    [Theory]
    [InlineData(443, true)]
    [InlineData(444, false)]
    public void Wraps_OnlyWhenTheShortestNameAndTheButtonsDoNotFit(double headerWidth, bool expected)
    {
        Assert.Equal(expected, DiffHeaderFit.Wraps(headerWidth, 12, 12, 300));
    }
}
