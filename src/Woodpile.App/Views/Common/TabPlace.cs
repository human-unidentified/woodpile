using Avalonia.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>What the shared lists showed when the window left a tab.</summary>
internal sealed record TabPlace(
    HistoryPlace? History,
    string? SelectedSha,
    double SidebarOffset,
    (ListBox List, string Key, double Y)? Sidebar)
{
    /// <returns>False when the place is gone, or when another commit was selected while the tab was not active.</returns>
    public bool CanRestoreHistory(string? selectedSha, Func<string, int> indexOf)
    {
        if (History is { } history && indexOf(history.Sha) < 0)
        {
            return false;
        }

        // A reload can replace a selected commit that is gone. That is not a choice of the user.
        return selectedSha is null || SelectedSha is null || selectedSha == SelectedSha || indexOf(SelectedSha) < 0;
    }
}
