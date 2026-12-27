using Avalonia.Media;
using Woodpile.App.Highlighting;

namespace Woodpile.App.Themes;

/// <summary>Makes a theme color readable on the rows of the diff. Themes are made for other backgrounds.</summary>
internal static class SyntaxContrast
{
    public static IReadOnlyList<string> BackgroundKeys { get; } =
        ["WpPaneBrush", "WpBgBrush", "WpCardBrush", "WpAddBgBrush", "WpDelBgBrush"];

    /// <summary>The backgrounds for text on a changed word. They are stronger, so other text does not use them.</summary>
    public static IReadOnlyList<string> WordBackgroundKeys { get; } =
        [.. BackgroundKeys, "WpAddWordBgBrush", "WpDelWordBgBrush"];

    /// <param name="backgrounds">The colors of one of the key lists, in its order.</param>
    public static Rgb Readable(SyntaxColor color, bool dark, IReadOnlyList<Rgb> backgrounds)
    {
        // The contrast of a transparent color depends on the background. It is drawn solid, over the pane.
        var solid = new Rgb(
            Blend(color.Red, backgrounds[0].R, color.Alpha),
            Blend(color.Green, backgrounds[0].G, color.Alpha),
            Blend(color.Blue, backgrounds[0].B, color.Alpha));
        return AccentColors.Readable(solid, dark, backgrounds);
    }

    /// <summary>The readable color as a brush color. Syntax theme colors are data, not a design token.</summary>
    public static Color ReadableColor(SyntaxColor color, bool dark, IReadOnlyList<Rgb> backgrounds)
    {
        var readable = Readable(color, dark, backgrounds);
        return Color.FromRgb(readable.R, readable.G, readable.B);
    }

    private static byte Blend(byte front, byte back, byte alpha) =>
        (byte)(((front * alpha) + (back * (byte.MaxValue - alpha)) + (byte.MaxValue / 2)) / byte.MaxValue);
}
