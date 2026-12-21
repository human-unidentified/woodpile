namespace Woodpile.App.Views;

internal static class ProgressSheetWidth
{
    private const double WidthFraction = 0.6;
    private const double MinWidth = 560;
    private const double MaxWidth = 1100;
    private const double EdgeMargin = 16;

    public static double For(double available) =>
        Math.Min(
            Math.Clamp(available * WidthFraction, MinWidth, MaxWidth),
            Math.Max(0, available - (2 * EdgeMargin)));
}
