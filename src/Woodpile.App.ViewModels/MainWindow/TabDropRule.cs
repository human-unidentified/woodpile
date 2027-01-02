namespace Woodpile.App.ViewModels;

/// <summary>Where a dragged repository tab goes, from the horizontal centers of the tabs.</summary>
public static class TabDropRule
{
    // Slot 0 is before the first tab, slot centers.Count is after the last one.
    public static int SlotAt(IReadOnlyList<double> centers, double x) => centers.Count(center => center < x);

    public static int TargetIndex(int from, int slot) => slot > from ? slot - 1 : slot;
}
