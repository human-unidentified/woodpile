using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Woodpile.App.Controls;

internal sealed class ContentsTextMeasurer(Typeface typeface, double fontSize)
{
    private const int MaxCachedRuns = 2048;
    private const int MaxCachedChars = 256 * 1024;
    private readonly Dictionary<string, double> _widths = new(StringComparer.Ordinal);
    private int _cacheChars;

    public Typeface Typeface => typeface;

    public double EmSize => fontSize;

    public int CachedRuns => _widths.Count;

    public void Clear()
    {
        _widths.Clear();
        _cacheChars = 0;
    }

    public double Measure(string text)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        if (_widths.TryGetValue(text, out var width))
        {
            return width;
        }

        using var layout = new TextLayout(text, typeface, fontSize, Brushes.Black);
        width = layout.WidthIncludingTrailingWhitespace;
        if (MonoTextLine.CanUseAsciiCells(text))
        {
            return width;
        }

        if (_widths.Count >= MaxCachedRuns || _cacheChars + text.Length > MaxCachedChars)
        {
            Clear();
        }

        _widths.Add(text, width);
        _cacheChars += text.Length;
        return width;
    }
}
