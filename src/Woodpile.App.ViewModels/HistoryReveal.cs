namespace Woodpile.App.ViewModels;

public static class HistoryReveal
{
    // During a load the list can still show old rows, so a missing commit can be in the new ones.
    public static bool NeedsLoad(bool foundInList, bool showAllBranches, bool isLoading, bool force = false) =>
        force || (!foundInList && (!showAllBranches || isLoading));

    /// <param name="rowTop">The distance from the top of the visible part, negative above it.</param>
    /// <returns>The same offset when the whole row is visible, else the offset that puts the row in the middle.</returns>
    public static double OffsetToShow(double offset, double rowTop, double rowHeight, double viewport, double extent)
    {
        if (rowTop >= 0 && rowTop + rowHeight <= viewport)
        {
            return offset;
        }

        var middle = Math.Max(0, (viewport - rowHeight) / 2);
        return Math.Clamp(offset + rowTop - middle, 0, Math.Max(0, extent - viewport));
    }
}
