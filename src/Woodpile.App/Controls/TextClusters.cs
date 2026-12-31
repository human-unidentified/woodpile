using System.Text;

namespace Woodpile.App.Controls;

/// <summary>Caret steps over grapheme clusters and words. A step from an ASCII character does not scan the line.</summary>
internal static class TextClusters
{
    public static int Next(string text, int index) =>
        index >= text.Length ? text.Length : index + MonoTextGrid.NextClusterLength(text, index);

    public static int Previous(string text, int index)
    {
        var from = index - 1;
        // Two ASCII characters always have a boundary between them, so the scan can start there.
        while (from > 0 && (!char.IsAscii(text[from]) || !char.IsAscii(text[from - 1]) || (text[from - 1] == '\r' && text[from] == '\n')))
        {
            from--;
        }

        if (from <= 0)
        {
            from = 0;
        }

        while (Next(text, from) < index)
        {
            from = Next(text, from);
        }

        return from;
    }

    public static (int Start, int End) WordRange(string text, int index)
    {
        if (text.Length == 0)
        {
            return (0, 0);
        }

        var start = Previous(text, Math.Clamp(index, 0, text.Length - 1) + 1);
        var kind = Kind(text, start);
        var end = Next(text, start);
        while (start > 0 && Kind(text, Previous(text, start)) == kind)
        {
            start = Previous(text, start);
        }

        while (end < text.Length && Kind(text, end) == kind)
        {
            end = Next(text, end);
        }

        return (start, end);
    }

    /// <summary>The start of the next word, or the end of the text.</summary>
    public static int NextWord(string text, int index)
    {
        var end = WordRange(text, index).End;
        while (end < text.Length && Kind(text, end) == Space)
        {
            end = Next(text, end);
        }

        return end;
    }

    public static int PreviousWord(string text, int index)
    {
        while (index > 0 && Kind(text, Previous(text, index)) == Space)
        {
            index = Previous(text, index);
        }

        return index > 0 ? WordRange(text, Previous(text, index)).Start : 0;
    }

    private const int Space = 1;

    private static int Kind(string text, int index)
    {
        if (!Rune.TryGetRuneAt(text, index, out var rune))
        {
            return 2;
        }

        return Rune.IsLetterOrDigit(rune) || rune.Value == '_' ? 0 : Rune.IsWhiteSpace(rune) ? Space : 2;
    }
}
