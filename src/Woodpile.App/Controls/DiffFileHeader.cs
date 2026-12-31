using System.Globalization;
using Avalonia;
using Avalonia.Media;

namespace Woodpile.App.Controls;

/// <summary>The bar with the file name above each file of a diff of several files.</summary>
internal static class DiffFileHeader
{
    public const double Gap = 8;
    public const double Inset = 12;
    private const string Ellipsis = "\u2026";

    public static double Height(double fontSize) => Math.Max(24, fontSize * 2);

    public static Typeface Bold(Typeface typeface) => FontSafety.EnsureTypeface(
        new Typeface(typeface.FontFamily, FontStyle.Normal, FontWeight.SemiBold),
        FontSafety.DefaultDiffFamily);

    /// <summary>A path that does not fit is cut at its start, so the file name stays.</summary>
    /// <returns>The text, and the index of the first shown character of the path after a cut, else 0.</returns>
    public static (FormattedText Text, int Cut) Fit(string path, double width, Typeface typeface, double fontSize, IBrush brush)
    {
        FormattedText Create(int cut) => new(
            cut == 0 ? path : Shown(path, cut),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            brush);

        var whole = Create(0);
        if (whole.Width <= width || path.Length < 2)
        {
            return (whole, 0);
        }

        var low = 1;
        var high = path.Length - 1;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (Create(middle).Width <= width)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        if (char.IsLowSurrogate(path[low]))
        {
            low++;
        }

        return (Create(low), low);
    }

    public static string Shown(string path, int cut) => cut == 0 ? path : Ellipsis + path[cut..];

    public static void Draw(DrawingContext context, Rect bar, FormattedText name, IBrush background, IBrush border)
    {
        context.DrawRectangle(background, null, bar);
        context.DrawRectangle(border, null, new Rect(bar.X, bar.Y, bar.Width, 1));
        context.DrawRectangle(border, null, new Rect(bar.X, bar.Bottom - 1, bar.Width, 1));
        context.DrawText(name, new Point(bar.X + Inset, bar.Y + ((bar.Height - name.Height) / 2)));
    }
}
