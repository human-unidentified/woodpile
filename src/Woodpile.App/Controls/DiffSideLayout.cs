namespace Woodpile.App.Controls;

internal static class DiffSideLayout
{
    public static DiffSide EnsureValid(DiffSide side) => side switch
    {
        DiffSide.Left => DiffSide.Left,
        DiffSide.Right => DiffSide.Right,
        _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Unknown diff side."),
    };

    public static void Validate(DiffSide? side)
    {
        if (side is { } value)
        {
            EnsureValid(value);
        }
    }

    /// <summary>Picks the line of a side. A null side or a full-width row uses the left text.</summary>
    public static T? PickLine<T>(DiffSide? side, bool fullWidthRow, T? left, T? right) where T : class
    {
        Validate(side);
        return fullWidthRow || side != DiffSide.Right ? left : right;
    }

    public static double TextOrigin(
        DiffSide side,
        bool sideBySide,
        bool fullWidthRow,
        double width,
        double textLeft,
        double sideTextLeft)
    {
        EnsureValid(side);
        if (!sideBySide)
        {
            return textLeft;
        }

        return side == DiffSide.Right && !fullWidthRow ? Math.Floor(width / 2.0) + sideTextLeft : sideTextLeft;
    }
}
