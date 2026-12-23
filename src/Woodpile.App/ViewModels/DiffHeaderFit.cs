namespace Woodpile.App.ViewModels;

public static class DiffHeaderFit
{
    // Four buttons and a short file name need about 560 units at the default 12 unit font.
    private const int OneLineWidthPerFontUnit = 46;

    // The width of the whole header, not of its content. The wrapped header has a smaller padding,
    // so a decision from the inner width changes its own input and the layout never ends.
    public static bool Wraps(double headerWidth, double fontSize, double oneLineSidePadding) =>
        headerWidth - (2 * oneLineSidePadding) < OneLineWidthPerFontUnit * fontSize;
}
