using System.Globalization;

namespace Woodpile.App.Controls;

/// <summary>Row height and gutter width for the diff font. The formulas match <c>DiffViewControl</c>.</summary>
public static class MonoTextMetrics
{
    public const double DefaultFontSize = 13.0;

    public const double NumberPadding = 6.0;

    public static double ClampFontSize(double fontSize) =>
        Math.Clamp(fontSize is > 0 and < 100 ? fontSize : DefaultFontSize, 6.0, 48.0);

    public static double RowHeight(double fontSize) => Math.Max(10.0, Math.Ceiling(fontSize * 1.55));

    public static double GutterWidth(double fontSize) => Math.Max(30.0, Math.Round(fontSize * (40.0 / 12.0)));

    public static double LineNumberGutterWidth(double fontSize, double charWidth, int lineCount)
    {
        var digits = Math.Max(1, lineCount.ToString(CultureInfo.InvariantCulture).Length);
        var numbers = Math.Ceiling(digits * charWidth) + (NumberPadding * 2);
        return Math.Max(GutterWidth(fontSize), numbers);
    }
}
