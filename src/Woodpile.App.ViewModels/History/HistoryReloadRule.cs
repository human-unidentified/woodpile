namespace Woodpile.App.ViewModels;

/// <summary>Says when a reload can replace the shown rows, so the list does not go empty or jump.</summary>
public static class HistoryReloadRule
{
    // Below the first visible commit the list needs rows for one screen, or it cannot scroll to that commit.
    private const int RowsBelow = 100;

    // A commit can move down when other branches show. Past this distance it is not in the new history.
    private const int MaxShift = 5000;

    /// <param name="indexOf">Gives the index in the new rows, or -1 for a commit that is not loaded yet.</param>
    /// <param name="oldIndexOf">Gives the index in the shown rows, or -1.</param>
    /// <param name="revealSha">The commit that the user asked for. The list waits for it without a limit.</param>
    /// <param name="firstVisibleSha">Null when the list is at its top.</param>
    public static bool CanShow(
        Func<string, int> indexOf,
        int count,
        Func<string, int> oldIndexOf,
        string? revealSha,
        string? selectedSha,
        string? firstVisibleSha)
    {
        if (revealSha is not null)
        {
            return IsLoaded(revealSha);
        }

        var top = firstVisibleSha is null ? 0 : oldIndexOf(firstVisibleSha);
        // A selected commit below the visible rows can get its mark later.
        var isSelectedBelow = selectedSha is null || oldIndexOf(selectedSha) > top + RowsBelow;
        return (firstVisibleSha is null || IsLoaded(firstVisibleSha) || IsGone(firstVisibleSha))
            && (isSelectedBelow || indexOf(selectedSha!) >= 0 || IsGone(selectedSha!));

        bool IsLoaded(string sha) => indexOf(sha) is var index and >= 0 && index + RowsBelow <= count;

        bool IsGone(string sha) => count > (2 * Math.Max(0, oldIndexOf(sha))) + MaxShift;
    }
}
