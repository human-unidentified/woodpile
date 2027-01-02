namespace Woodpile.App.ViewModels;

/// <summary>What the details show for the selected history rows. Row 0 is the newest commit.</summary>
/// <param name="Shown">The commit to show, or the newer side of a comparison. Null when nothing is selected.</param>
/// <param name="Older">The older side of a comparison. Null for one commit.</param>
public readonly record struct HistorySelection(int? Shown, int? Older)
{
    /// <param name="indexes">The selected row indexes. The history can have 300,000 rows, so callers pass indexes and not rows.</param>
    /// <param name="currentIndex">Finds the row of the commit that is shown now. Called only for three or more rows.</param>
    public static HistorySelection Resolve(IReadOnlyList<int> indexes, Func<int> currentIndex)
    {
        switch (indexes.Count)
        {
            case 0:
                return default;
            case 1:
                return new HistorySelection(indexes[0], null);
            case 2:
                return new HistorySelection(Math.Min(indexes[0], indexes[1]), Math.Max(indexes[0], indexes[1]));
            default:
                var current = currentIndex();
                return new HistorySelection(indexes.Contains(current) ? current : indexes.Min(), null);
        }
    }
}
