using System.Globalization;
using System.Text;

namespace Woodpile.App.Controls;

/// <summary>
/// Cell widths and grapheme boundaries for monospace Contents lines. A tab stops every four cells
/// and a wide grapheme cluster takes two cells.
/// </summary>
internal static class MonoTextGrid
{
    public const int TabWidth = 4;

    public static int NextClusterLength(string text, int index)
    {
        var length = StringInfo.GetNextTextElementLength(text.AsSpan(index));
        return length > 0 && index + length <= text.Length ? length : 1;
    }

    public static int ClusterCellWidth(
        string text,
        int index,
        int length,
        int cellColumn,
        out bool visible)
    {
        if (length == 1 && text[index] == '\t')
        {
            visible = true;
            return TabWidth - (cellColumn % TabWidth);
        }

        if (text[index] == '\r' || text[index] < ' ' && text[index] != '\t')
        {
            visible = false;
            return 0;
        }

        if (!Rune.TryGetRuneAt(text, index, out var rune))
        {
            visible = true;
            return 1;
        }

        var width = BaseWidth(rune);
        if (width == 0)
        {
            visible = false;
            return 0;
        }

        if (text.AsSpan(index, length).IndexOf('\uFE0F') >= 0)
        {
            width = Math.Max(width, 2);
        }

        visible = true;
        return width;
    }

    private static int BaseWidth(Rune rune)
    {
        var category = Rune.GetUnicodeCategory(rune);
        if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark
            or UnicodeCategory.Format or UnicodeCategory.Control)
        {
            return 0;
        }

        return IsWide(rune.Value) ? 2 : 1;
    }

    private static bool IsWide(int value) =>
        value is >= 0x1100 and <= 0x115F
        || value is 0x2329 or 0x232A
        || (value is >= 0x2E80 and <= 0xA4CF && value != 0x303F)
        || value is >= 0xAC00 and <= 0xD7A3
        || value is >= 0xF900 and <= 0xFAFF
        || value is >= 0xFE10 and <= 0xFE19
        || value is >= 0xFE30 and <= 0xFE6F
        || value is >= 0xFF00 and <= 0xFF60
        || value is >= 0xFFE0 and <= 0xFFE6
        || value is >= 0x1F000 and <= 0x1FAFF
        || value is >= 0x20000 and <= 0x3FFFD;
}
