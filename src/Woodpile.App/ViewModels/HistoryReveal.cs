namespace Woodpile.App.ViewModels;

public static class HistoryReveal
{
    // During a load the list can still show old rows, so a missing commit can be in the new ones.
    public static bool NeedsLoad(bool foundInList, bool showAllBranches, bool isLoading) =>
        !foundInList && (!showAllBranches || isLoading);
}
