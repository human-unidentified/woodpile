namespace Woodpile.App.ViewModels;

public static class DiffHeaderFit
{
    // A long file name is cut down to this width before the buttons move to the second line.
    private const int MinTitleWidthPerFontUnit = 10;

    // The width of the whole header, not of its content. The wrapped header has a smaller padding,
    // so a decision from the inner width changes its own input and the layout never ends.
    public static bool Wraps(double headerWidth, double fontSize, double oneLineSidePadding, double buttonsWidth) =>
        headerWidth - (2 * oneLineSidePadding) < (MinTitleWidthPerFontUnit * fontSize) + buttonsWidth;

    // The lines that a wrap panel of this width needs for the buttons.
    public static int Lines(IReadOnlyList<double> widths, double spacing, double rowWidth)
    {
        var lines = 1;
        var used = 0.0;
        foreach (var width in widths)
        {
            if (used > 0 && used + spacing + width > rowWidth)
            {
                lines++;
                used = 0;
            }

            used += used > 0 ? spacing + width : width;
        }

        return lines;
    }
}
