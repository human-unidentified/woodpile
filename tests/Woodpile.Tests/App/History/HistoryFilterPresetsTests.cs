using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class HistoryFilterPresetsTests
{
    [Fact]
    public void Range_LastDaysIncludeTodayAndThePreviousDays()
    {
        var today = new DateOnly(2025, 3, 15);

        Assert.Equal((today.AddDays(-6), today), HistoryFilterPresets.Range(HistoryDatePreset.Last7Days, today));
        Assert.Equal((today.AddDays(-29), today), HistoryFilterPresets.Range(HistoryDatePreset.Last30Days, today));
        Assert.Equal((new DateOnly(2025, 1, 1), today), HistoryFilterPresets.Range(HistoryDatePreset.ThisYear, today));
        Assert.Equal(((DateOnly?)null, (DateOnly?)null), HistoryFilterPresets.Range(HistoryDatePreset.AnyTime, today));
        Assert.Equal(((DateOnly?)null, (DateOnly?)null), HistoryFilterPresets.Range(HistoryDatePreset.Custom, today));
    }

    [Fact]
    public void LabelsAndIndexes_MatchThePresetOrder()
    {
        Assert.Equal(
            ["Any time", "Last 7 days", "Last 30 days", "This year", "Custom range"],
            HistoryFilterPresets.Labels);
        Assert.Equal(HistoryDatePreset.Last30Days, HistoryFilterPresets.FromIndex(2));
        Assert.Equal(HistoryDatePreset.Custom, HistoryFilterPresets.FromIndex(4));
        Assert.Equal(HistoryDatePreset.AnyTime, HistoryFilterPresets.FromIndex(-1));
        Assert.Equal(HistoryDatePreset.AnyTime, HistoryFilterPresets.FromIndex(99));
    }
}
