namespace Woodpile.App.ViewModels;

public static class HistoryFilterPresets
{
    public const int AnyTimeIndex = (int)HistoryDatePreset.AnyTime;
    public const int CustomIndex = (int)HistoryDatePreset.Custom;

    public static IReadOnlyList<string> Labels { get; } =
    [
        "Any time",
        "Last 7 days",
        "Last 30 days",
        "This year",
        "Custom range",
    ];

    public static HistoryDatePreset FromIndex(int index) =>
        Enum.IsDefined(typeof(HistoryDatePreset), index) ? (HistoryDatePreset)index : HistoryDatePreset.AnyTime;

    public static (DateOnly? From, DateOnly? To) Range(HistoryDatePreset preset, DateOnly today) => preset switch
    {
        HistoryDatePreset.Last7Days => (today.AddDays(-6), today),
        HistoryDatePreset.Last30Days => (today.AddDays(-29), today),
        HistoryDatePreset.ThisYear => (new DateOnly(today.Year, 1, 1), today),
        _ => (null, null),
    };
}
