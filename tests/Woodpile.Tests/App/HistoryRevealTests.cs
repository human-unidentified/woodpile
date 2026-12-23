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
}
