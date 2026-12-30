namespace Woodpile.App.Controls;

internal readonly record struct DiffTextPosition(int Row, int Column) : IComparable<DiffTextPosition>
{
    public int CompareTo(DiffTextPosition other) =>
        Row != other.Row ? Row.CompareTo(other.Row) : Column.CompareTo(other.Column);
}

/// <summary>A character range over the rows of a diff. In side by side mode it covers one side only.</summary>
internal sealed class DiffTextSelection
{
    public DiffSide Side { get; private set; }

    public DiffTextPosition Anchor { get; private set; }

    public DiffTextPosition Caret { get; private set; }

    public bool HasAnchor { get; private set; }

    public bool IsEmpty => !HasAnchor || Anchor == Caret;

    public void Clear()
    {
        HasAnchor = false;
        Anchor = default;
        Caret = default;
    }

    public void Begin(DiffSide side, DiffTextPosition position)
    {
        Side = DiffSideLayout.EnsureValid(side);
        Anchor = position;
        Caret = position;
        HasAnchor = true;
    }

    public void Extend(DiffTextPosition position)
    {
        if (!HasAnchor)
        {
            Begin(DiffSide.Left, position);
            return;
        }

        Caret = position;
    }

    public void Set(DiffSide side, DiffTextPosition anchor, DiffTextPosition caret)
    {
        Side = DiffSideLayout.EnsureValid(side);
        Anchor = anchor;
        Caret = caret;
        HasAnchor = true;
    }

    public void SelectAll(DiffSide side, int rowCount)
    {
        side = DiffSideLayout.EnsureValid(side);
        if (rowCount <= 0)
        {
            Clear();
            return;
        }

        Set(side, new DiffTextPosition(0, 0), new DiffTextPosition(rowCount - 1, int.MaxValue));
    }

    public (int Start, int End)? RowRange(int row, int length)
    {
        if (IsEmpty)
        {
            return null;
        }

        var first = Anchor.CompareTo(Caret) <= 0 ? Anchor : Caret;
        var last = Anchor.CompareTo(Caret) <= 0 ? Caret : Anchor;
        if (row < first.Row || row > last.Row)
        {
            return null;
        }

        var start = row == first.Row ? Math.Min(first.Column, length) : 0;
        var end = row == last.Row ? Math.Min(last.Column, length) : length;
        return (start, end);
    }

    public bool Covers(int row) =>
        !IsEmpty && row >= Math.Min(Anchor.Row, Caret.Row) && row <= Math.Max(Anchor.Row, Caret.Row);

    public bool ContinuesAfter(int row)
    {
        var lastRow = Math.Max(Anchor.Row, Caret.Row);
        return !IsEmpty && row < lastRow;
    }

    /// <summary>Builds the selected text. A row whose text is <c>null</c> adds nothing, not even a line break.</summary>
    public string BuildText(int rowCount, Func<int, string?> textAt)
    {
        if (IsEmpty)
        {
            return string.Empty;
        }

        var firstRow = Math.Min(Anchor.Row, Caret.Row);
        var lastRow = Math.Min(Math.Max(Anchor.Row, Caret.Row), rowCount - 1);
        var parts = new List<string>();
        for (var row = Math.Max(0, firstRow); row <= lastRow; row++)
        {
            if (textAt(row) is not { } text || RowRange(row, ContentLength(text)) is not { } range)
            {
                continue;
            }

            var start = SnapToPair(text, range.Start);
            var end = SnapToPair(text, range.End);
            parts.Add(text[start..end]);
        }

        return string.Join('\n', parts);
    }

    public const int TabSize = 4;

    /// <summary>Length without a trailing carriage return.</summary>
    public static int ContentLength(string text) =>
        text.Length > 0 && text[^1] == '\r' ? text.Length - 1 : text.Length;

    public static string ExpandTabs(string text)
    {
        if (!text.Contains('\t'))
        {
            return text;
        }

        var result = new System.Text.StringBuilder(text.Length + 16);
        foreach (var c in text)
        {
            if (c == '\t')
            {
                result.Append(' ', TabSize - (result.Length % TabSize));
            }
            else
            {
                result.Append(c);
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// The length of the drawn text before a source index, when <paramref name="length"/> characters stand
    /// before <paramref name="from"/>. Drawn text has spaces for tabs and no carriage return.
    /// </summary>
    public static int DrawnLength(string text, int from, int index, int length)
    {
        for (var i = from; i < index && i < text.Length; i++)
        {
            length += text[i] switch
            {
                '\r' => 0,
                '\t' => TabSize - (length % TabSize),
                _ => 1,
            };
        }

        return length;
    }

    public static int DisplayColumn(string text, int index)
    {
        var column = 0;
        for (var i = 0; i < index && i < text.Length; i++)
        {
            column += CellWidth(text[i], column);
        }

        return column;
    }

    /// <summary>The source index at the nearest character edge of a display column.</summary>
    public static int ColumnToIndex(string text, int displayColumn)
    {
        var length = ContentLength(text);
        var column = 0;
        for (var i = 0; i < length; i++)
        {
            var width = CellWidth(text[i], column);
            if (displayColumn - column <= width / 2.0)
            {
                return SnapToPair(text, i);
            }

            column += width;
        }

        return length;
    }

    /// <summary>The source index of the character that covers a display column.</summary>
    public static int CharIndexAtColumn(string text, int displayColumn)
    {
        var length = ContentLength(text);
        var column = 0;
        for (var i = 0; i < length; i++)
        {
            column += CellWidth(text[i], column);
            if (displayColumn < column)
            {
                return SnapToPair(text, i);
            }
        }

        return Math.Max(length - 1, 0);
    }

    private static int CellWidth(char c, int column) => c == '\t' ? TabSize - (column % TabSize) : 1;

    private static int SnapToPair(string text, int index) =>
        index > 0 && index < text.Length && char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1])
            ? index - 1
            : index;

    public static int ColumnAt(double x, double textLeft, double charWidth, int length)
    {
        if (charWidth <= 0)
        {
            return 0;
        }

        return Math.Clamp((int)Math.Round((x - textLeft) / charWidth), 0, length);
    }

    /// <summary>The source index at the nearest character edge for a pointer x.</summary>
    public static int IndexAt(string text, double x, double textLeft, double charWidth) =>
        ColumnToIndex(text, ColumnAt(x, textLeft, charWidth, DisplayColumn(text, text.Length)));

    public static DiffSide SideAt(double x, double width) => x >= Math.Floor(width / 2.0) ? DiffSide.Right : DiffSide.Left;

    public static int CharAt(double x, double textLeft, double charWidth, int length)
    {
        if (charWidth <= 0 || length == 0)
        {
            return 0;
        }

        return Math.Clamp((int)Math.Floor((x - textLeft) / charWidth), 0, length - 1);
    }

    public static (int Start, int End) WordRange(string text, int index)
    {
        if (text.Length == 0)
        {
            return (0, 0);
        }

        index = Math.Clamp(index, 0, text.Length - 1);
        var kind = CharKind(text[index]);
        var start = index;
        while (start > 0 && CharKind(text[start - 1]) == kind)
        {
            start--;
        }

        var end = index + 1;
        while (end < text.Length && CharKind(text[end]) == kind)
        {
            end++;
        }

        return (start, end);
    }

    private static int CharKind(char c) =>
        char.IsLetterOrDigit(c) || c == '_' ? 0 : char.IsWhiteSpace(c) ? 1 : 2;
}
