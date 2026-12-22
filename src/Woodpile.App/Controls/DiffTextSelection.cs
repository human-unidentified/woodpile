namespace Woodpile.App.Controls;

internal readonly record struct DiffTextPosition(int Row, int Column) : IComparable<DiffTextPosition>
{
    public int CompareTo(DiffTextPosition other) =>
        Row != other.Row ? Row.CompareTo(other.Row) : Column.CompareTo(other.Column);
}

/// <summary>A character range over the rows of a diff. In side by side mode it covers one side only.</summary>
internal sealed class DiffTextSelection
{
    public int Side { get; private set; }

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

    public void Begin(int side, DiffTextPosition position)
    {
        Side = side;
        Anchor = position;
        Caret = position;
        HasAnchor = true;
    }

    public void Extend(DiffTextPosition position)
    {
        if (!HasAnchor)
        {
            Begin(0, position);
            return;
        }

        Caret = position;
    }

    public void Set(int side, DiffTextPosition anchor, DiffTextPosition caret)
    {
        Side = side;
        Anchor = anchor;
        Caret = caret;
        HasAnchor = true;
    }

    public void SelectAll(int side, int rowCount)
    {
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
            if (textAt(row) is not { } text || RowRange(row, text.Length) is not { } range)
            {
                continue;
            }

            parts.Add(text[range.Start..range.End]);
        }

        return string.Join('\n', parts);
    }

    public static int ColumnAt(double x, double textLeft, double charWidth, int length)
    {
        if (charWidth <= 0)
        {
            return 0;
        }

        return Math.Clamp((int)Math.Round((x - textLeft) / charWidth), 0, length);
    }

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
