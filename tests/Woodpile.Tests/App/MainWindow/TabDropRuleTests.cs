using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class TabDropRuleTests
{
    private static readonly double[] Centers = [50, 150, 250];

    [Theory]
    [InlineData(0, 10, 0)]
    [InlineData(0, 999, 2)]
    [InlineData(1, 60, 1)]
    [InlineData(1, 240, 1)]
    [InlineData(0, 160, 1)]
    [InlineData(2, 40, 0)]
    [InlineData(2, 140, 1)]
    public void Drop_GivesTheNewIndex(int from, double x, int expected) =>
        Assert.Equal(expected, TabDropRule.TargetIndex(from, TabDropRule.SlotAt(Centers, x)));
}
