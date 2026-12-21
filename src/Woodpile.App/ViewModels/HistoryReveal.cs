namespace Woodpile.App.ViewModels;

public static class HistoryReveal
{
    public static bool NeedsAllBranches(bool foundInList, bool showAllBranches) => !foundInList && !showAllBranches;
}
