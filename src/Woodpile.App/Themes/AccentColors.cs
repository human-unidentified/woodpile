namespace Woodpile.App.Themes;

internal static class AccentColors
{
    public const double TextContrast = 4.5;
    public const double FillContrast = 3.0;

    public static readonly Rgb White = new(255, 255, 255);
    public static readonly Rgb Black = new(0, 0, 0);

    public static IReadOnlyList<string> TextBackgroundKeys { get; } =
        ["WpBgBrush", "WpPaneBrush", "WpCardBrush", "WpHoverBrush", "WpSelBrush", "WpInputBrush"];

    public static IReadOnlyList<string> FillBackgroundKeys { get; } =
        ["WpBgBrush", "WpPaneBrush", "WpCardBrush"];

    public static double Luminance(Rgb color) =>
        (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));

    public static double Contrast(Rgb first, Rgb second)
    {
        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    public static Rgb TextColor(Rgb accent, bool dark, IReadOnlyList<Rgb> backgrounds) =>
        dark
            ? Shift(accent, White, 45, TextContrast, backgrounds)
            : Shift(accent, Black, 0, TextContrast, backgrounds);

    public static Rgb FillColor(Rgb accent, bool dark, IReadOnlyList<Rgb> backgrounds) =>
        Shift(accent, dark ? White : Black, 0, FillContrast, backgrounds);

    /// <summary>The color, or its nearest shade that reaches the text contrast.</summary>
    public static Rgb Readable(Rgb color, bool dark, IReadOnlyList<Rgb> backgrounds) =>
        Shift(color, dark ? White : Black, 0, TextContrast, backgrounds);

    public static Rgb ForegroundOn(Rgb fill)
    {
        var white = Contrast(fill, White);
        return white >= TextContrast || white >= Contrast(fill, Black) ? White : Black;
    }

    public static double MinContrast(Rgb color, IReadOnlyList<Rgb> backgrounds)
    {
        var min = double.MaxValue;
        foreach (var background in backgrounds)
        {
            min = Math.Min(min, Contrast(color, background));
        }

        return min;
    }

    private static Rgb Shift(Rgb color, Rgb target, int startPercent, double ratio, IReadOnlyList<Rgb> backgrounds)
    {
        var percent = startPercent;
        var shifted = Mix(color, target, percent);
        while (percent < 100 && MinContrast(shifted, backgrounds) < ratio)
        {
            percent++;
            shifted = Mix(color, target, percent);
        }

        return shifted;
    }

    private static Rgb Mix(Rgb color, Rgb target, int percent)
    {
        var t = percent / 100.0;
        return new Rgb(Channel(color.R, target.R, t), Channel(color.G, target.G, t), Channel(color.B, target.B, t));
    }

    private static byte Channel(byte from, byte to, double t) => (byte)Math.Round(from + ((to - from) * t));

    private static double Linear(byte channel)
    {
        var v = channel / 255.0;
        return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }
}
