using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class HistoryRevealTests
{
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    public void NeedsAllBranches_OnlyWhenTheCommitIsMissingFromTheCurrentBranchList(
        bool foundInList,
        bool showAllBranches,
        bool expected)
    {
        Assert.Equal(expected, HistoryReveal.NeedsAllBranches(foundInList, showAllBranches));
    }
}
