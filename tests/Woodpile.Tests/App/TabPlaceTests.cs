using Woodpile.App.ViewModels;
using Woodpile.App.Views;

namespace Woodpile.Tests.App;

public sealed class TabPlaceTests
{
    [Theory]
    [InlineData("c30", "c5", "c5", true)]
    [InlineData(null, "c5", "c5", true)]
    [InlineData("c30", null, null, true)]
    [InlineData("c30", null, "c0", true)]
    [InlineData("c30", "c5", "c70", false)]
    [InlineData("c30", "gone", "c0", true)]
    [InlineData("gone", "c5", "c5", false)]
    public void History_IsRestoredUnlessThePlaceIsGoneOrAnotherCommitWasSelected(
        string? firstVisible,
        string? selectedBefore,
        string? selectedNow,
        bool expected)
    {
        HistoryPlace? history = firstVisible is null ? null : new HistoryPlace(firstVisible, -4);
        var place = new TabPlace(history, selectedBefore, 0, null);

        Assert.Equal(expected, place.CanRestoreHistory(selectedNow, sha => sha == "gone" ? -1 : 1));
    }
}
