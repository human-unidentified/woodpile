using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.Controls;

/// <summary>
/// The changed words of the lines of one diff, found when a row is drawn. The pairs of a block are kept,
/// because each row of the block needs them.
/// </summary>
internal sealed class DiffWordMarks
{
    private readonly IReadOnlyList<DiffLine> _lines;
    private readonly IReadOnlyList<SideBySideRow> _rows;
    private readonly Dictionary<int, Block> _lineBlocks = [];
    private readonly Dictionary<int, Block> _rowBlocks = [];

    public DiffWordMarks(IReadOnlyList<DiffLine> lines, IReadOnlyList<SideBySideRow> rows)
    {
        _lines = lines;
        _rows = rows;
    }

    /// <summary>The marks of a line of the inline view.</summary>
    public IReadOnlyList<TextRange>? ForLine(int index)
    {
        var kind = _lines[index].Kind;
        if (!IsChange(kind) || Bounds(index, _lines.Count, i => IsChange(_lines[i].Kind)) is not var (start, end))
        {
            return null;
        }

        if (!_lineBlocks.TryGetValue(start, out var block))
        {
            var lines = Enumerable.Range(start, end - start).Select(i => _lines[i]).ToList();
            block = Block.Of(
                lines.Where(line => line.Kind == DiffLineKind.Removed),
                lines.Where(line => line.Kind == DiffLineKind.Added));
            _lineBlocks.Add(start, block);
        }

        var position = 0;
        for (var i = start; i < index; i++)
        {
            if (_lines[i].Kind == kind)
            {
                position++;
            }
        }

        return kind == DiffLineKind.Removed ? block.Compare(position)?.Old : block.CompareNew(position)?.New;
    }

    /// <summary>The marks of both sides of a row of the side by side view.</summary>
    public (IReadOnlyList<TextRange>? Left, IReadOnlyList<TextRange>? Right) ForRow(int index)
    {
        if (!IsChange(_rows[index]) || Bounds(index, _rows.Count, i => IsChange(_rows[i])) is not var (start, end))
        {
            return (null, null);
        }

        if (!_rowBlocks.TryGetValue(start, out var block))
        {
            var rows = Enumerable.Range(start, end - start).Select(i => _rows[i]).ToList();
            block = Block.Of(rows.Select(row => row.Left).OfType<DiffLine>(), rows.Select(row => row.Right).OfType<DiffLine>());
            _rowBlocks.Add(start, block);
        }

        // Each side of a block fills its rows from the top, so the row gives the position on both sides.
        var position = index - start;
        return (block.Compare(position)?.Old, block.CompareNew(position)?.New);
    }

    /// <summary>
    /// Cuts a span at the edges of the marks. The marks are in order and do not overlap.
    /// </summary>
    public static IEnumerable<(TextRange Piece, bool OnMark)> Split(TextRange span, IReadOnlyList<TextRange> marks)
    {
        var from = span.Start;
        var end = span.Start + span.Length;
        foreach (var mark in marks)
        {
            var markStart = Math.Max(mark.Start, from);
            var markEnd = Math.Min(mark.Start + mark.Length, end);
            if (markEnd <= markStart)
            {
                continue;
            }

            if (markStart > from)
            {
                yield return (new TextRange(from, markStart - from), false);
            }

            yield return (new TextRange(markStart, markEnd - markStart), true);
            from = markEnd;
        }

        if (end > from)
        {
            yield return (new TextRange(from, end - from), false);
        }
    }

    private static bool IsChange(DiffLineKind kind) => kind is DiffLineKind.Added or DiffLineKind.Removed;

    private static bool IsChange(SideBySideRow row) =>
        row.Left?.Kind == DiffLineKind.Removed || row.Right?.Kind == DiffLineKind.Added;

    // Null for a block over the limit. The search stops there, so a huge block costs no more than a small one.
    private static (int Start, int End)? Bounds(int index, int count, Func<int, bool> isChange)
    {
        var start = index;
        while (start > 0 && index - start <= ChangedWords.MaxBlockLines && isChange(start - 1))
        {
            start--;
        }

        var end = index + 1;
        while (end < count && end - start <= ChangedWords.MaxBlockLines && isChange(end))
        {
            end++;
        }

        return end - start > ChangedWords.MaxBlockLines ? null : (start, end);
    }

    private sealed class Block
    {
        private readonly IReadOnlyList<string> _removed;
        private readonly IReadOnlyList<string> _added;
        private readonly int[] _newOfOld;

        private Block(IReadOnlyList<string> removed, IReadOnlyList<string> added)
        {
            _removed = removed;
            _added = added;
            _newOfOld = ChangedWords.Pair(removed, added);
        }

        public static Block Of(IEnumerable<DiffLine> removed, IEnumerable<DiffLine> added) =>
            new(removed.Select(line => line.Text).ToList(), added.Select(line => line.Text).ToList());

        public ChangedParts? Compare(int old) =>
            old < _removed.Count && _newOfOld[old] >= 0
                ? ChangedWords.Compare(_removed[old], _added[_newOfOld[old]])
                : null;

        public ChangedParts? CompareNew(int position)
        {
            var old = Array.IndexOf(_newOfOld, position);
            return old < 0 ? null : Compare(old);
        }
    }
}
