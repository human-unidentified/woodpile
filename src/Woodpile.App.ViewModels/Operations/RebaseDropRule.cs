namespace Woodpile.App.ViewModels;

public enum RebaseDropKind { Between, Into }

/// <param name="Index">Between: the slot, from 0 to the number of rows. Into: the row.</param>
public readonly record struct RebaseDrop(RebaseDropKind Kind, int Index);

public readonly record struct RebaseRowBounds(RebaseListItem Item, double Top, double Bottom);

/// <summary>What a drop of a dragged line at a height of the rebase list does.</summary>
public static class RebaseDropRule
{
    /// <param name="rows">The lines on the screen, from top to bottom.</param>
    /// <returns>Null when the drop changes nothing.</returns>
    public static RebaseDrop? Find(IReadOnlyList<RebaseRowBounds> rows, RebaseListItem dragged, double y)
    {
        if (rows.Count == 0)
        {
            return null;
        }

        var hit = rows.FirstOrDefault(row => y < row.Bottom, rows[^1]);
        var target = hit.Item;
        var canSquash = target.RowIndex != dragged.RowIndex && !target.IsDeleted && !dragged.IsDeleted;
        var edge = (hit.Bottom - hit.Top) * (canSquash ? 0.25 : 0.5);
        var isLastLine = target.IsMember ? target.Member!.Sha == target.Row.Commits[0].Sha : !target.IsExpanded;
        var isAbove = !target.IsMember && y < hit.Top + edge;
        var isBelow = isLastLine && y >= hit.Bottom - edge;
        if (!isAbove && !isBelow)
        {
            if (canSquash)
            {
                return new RebaseDrop(RebaseDropKind.Into, target.RowIndex);
            }

            if (target.RowIndex == dragged.RowIndex)
            {
                return null;
            }

            var block = rows.Where(row => row.Item.RowIndex == target.RowIndex).ToList();
            isAbove = y < (block[0].Top + block[^1].Bottom) / 2;
        }

        var slot = isAbove ? target.RowIndex : target.RowIndex + 1;
        return !dragged.IsMember && (slot == dragged.RowIndex || slot == dragged.RowIndex + 1)
            ? null
            : new RebaseDrop(RebaseDropKind.Between, slot);
    }
}
