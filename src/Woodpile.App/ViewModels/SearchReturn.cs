namespace Woodpile.App.ViewModels;

/// <summary>Says what the history shows when a search ends.</summary>
public static class SearchReturn
{
    /// <returns>The commit to select, and true when the list moves to it. Else the list goes back to its old place.</returns>
    public static (string? Sha, bool Reveal) Resolve(string? chosenInSearch, string? selectedBefore, Func<string, int> indexOf)
    {
        if (chosenInSearch is not null && indexOf(chosenInSearch) >= 0)
        {
            return (chosenInSearch, true);
        }

        return (selectedBefore is not null && indexOf(selectedBefore) >= 0 ? selectedBefore : null, false);
    }
}
