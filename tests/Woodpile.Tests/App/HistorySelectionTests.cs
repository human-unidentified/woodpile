using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class HistorySelectionTests
{
    [Fact]
    public void NoRows_ShowsNothing() =>
        Assert.Equal(new HistorySelection(null, null), HistorySelection.Resolve([], NotNeeded));

    [Fact]
    public void OneRow_ShowsIt() =>
        Assert.Equal(new HistorySelection(7, null), HistorySelection.Resolve([7], NotNeeded));

    [Theory]
    [InlineData(3, 9)]
    [InlineData(9, 3)]
    public void TwoRows_CompareOlderToNewer(int first, int second) =>
        Assert.Equal(new HistorySelection(3, 9), HistorySelection.Resolve([first, second], NotNeeded));

    [Fact]
    public void ManyRows_KeepTheShownCommitWhenItIsSelected() =>
        Assert.Equal(new HistorySelection(5, null), HistorySelection.Resolve([4, 5, 6], () => 5));

    [Fact]
    public void ManyRows_ShowTheNewestWhenTheShownCommitIsNotSelected() =>
        Assert.Equal(new HistorySelection(4, null), HistorySelection.Resolve([4, 5, 6], () => 1));

    private static int NotNeeded() => throw new InvalidOperationException("The current row is needed only for three or more rows.");
}
