using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class DiffHeaderFitTests
{
    [Theory]
    [InlineData(12, 12)]
    [InlineData(16, 12)]
    public void Wraps_GrowingHeaderWidth_ChangesOnlyOnce(double fontSize, double sidePadding)
    {
        var results = Enumerable.Range(0, 2000).Select(width => DiffHeaderFit.Wraps(width, fontSize, sidePadding)).ToList();

        Assert.True(results[0]);
        Assert.False(results[^1]);
        Assert.Single(results.Zip(results.Skip(1)), pair => pair.First != pair.Second);
    }

    [Theory]
    [InlineData(575, true)]
    [InlineData(576, false)]
    public void Wraps_DefaultFont_UsesTheWidthWithoutTheOneLinePadding(double headerWidth, bool expected)
    {
        Assert.Equal(expected, DiffHeaderFit.Wraps(headerWidth, 12, 12));
    }
}
