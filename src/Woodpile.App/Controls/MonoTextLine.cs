using System.Text;

namespace Woodpile.App.Controls;

/// <summary>
/// One line for the monospace cell view. Grapheme clusters stay whole and a bounded lazily built
/// chunk index keeps a slice of a long nonuniform line from scanning it from the start.
/// </summary>
internal sealed class MonoTextLine
{
    private const int ChunkChars = 256;

    private readonly string _text;
    private readonly bool _asciiCells;
    private readonly int _cells;
    private readonly bool _uniformCells;
    private int[]? _chunkCharStarts;
    private int[]? _chunkCellStarts;

    private MonoTextLine(string text, int cells, bool uniformCells, bool asciiCells)
    {
        _text = text;
        _cells = cells;
        _uniformCells = uniformCells;
        _asciiCells = asciiCells;
    }

    public int Cells => _cells;

    public bool UniformCells => _uniformCells;

    public bool IsAsciiCellLine => _asciiCells;

    public int ChunkCount => _chunkCharStarts?.Length ?? 1;

    /// <summary>The number of grapheme clusters the last lookup scanned; for bounded-scan tests.</summary>
    public int LastExaminedClusters { get; private set; }

    public static bool CanUseAsciiCells(string text)
    {
        foreach (var c in text)
        {
            if (c is >= ' ' and <= '~' or '\t')
            {
                continue;
            }

            return false;
        }

        return true;
    }

    public static MonoTextLine Analyze(string text)
    {
        if (TryAnalyzeAscii(text, out var cells, out var uniform))
        {
            return new MonoTextLine(text, cells, uniform, asciiCells: true);
        }

        cells = 0;
        uniform = true;
        for (var i = 0; i < text.Length;)
        {
            var length = MonoTextGrid.NextClusterLength(text, i);
            var width = MonoTextGrid.ClusterCellWidth(text, i, length, cells, out var visible);
            if (visible)
            {
                cells += width;
            }

            if (length != 1 || !visible || width != 1 || text[i] is '\t' or '\r'
                || !System.Text.Rune.TryGetRuneAt(text, i, out _))
            {
                uniform = false;
            }

            i += length;
        }

        return new MonoTextLine(text, cells, uniform, asciiCells: false);
    }

    public string Slice(int startCell, int endCell, out int actualStartCell)
    {
        LastExaminedClusters = 0;
        startCell = Math.Max(0, startCell);
        endCell = Math.Max(0, endCell);
        actualStartCell = startCell;
        if (startCell >= endCell || _text.Length == 0 || _cells == 0)
        {
            return string.Empty;
        }

        if (_uniformCells)
        {
            var start = Math.Clamp(startCell, 0, _text.Length);
            var end = Math.Clamp(endCell, start, _text.Length);
            actualStartCell = start;
            return _text[start..end];
        }

        EnsureIndex();
        var chunkCharStarts = _chunkCharStarts;
        var chunkCellStarts = _chunkCellStarts;
        int scanChar;
        int scanCell;
        if (chunkCharStarts is not null && chunkCellStarts is not null)
        {
            var chunk = FindChunk(chunkCellStarts, startCell);
            scanChar = chunkCharStarts[chunk];
            scanCell = chunkCellStarts[chunk];
        }
        else
        {
            scanChar = 0;
            scanCell = 0;
        }

        var capacity = (int)Math.Min(4096, Math.Max(16L, (long)endCell - startCell + 16));
        var builder = new StringBuilder(capacity);
        var cell = scanCell;
        var started = false;
        var i = scanChar;
        while (i < _text.Length && cell < endCell)
        {
            var length = MonoTextGrid.NextClusterLength(_text, i);
            LastExaminedClusters++;
            var width = MonoTextGrid.ClusterCellWidth(_text, i, length, cell, out var visible);
            if (visible)
            {
                var next = cell + width;
                if (next > startCell && cell < endCell)
                {
                    if (!started)
                    {
                        started = true;
                        actualStartCell = cell;
                    }

                    if (length == 1 && _text[i] == '\t')
                    {
                        builder.Append(' ', width);
                    }
                    else
                    {
                        builder.Append(_text, i, length);
                    }
                }

                cell = next;
            }

            i += length;
        }

        return builder.ToString();
    }

    /// <summary>
    /// The source index at a position in cells. With <paramref name="nearestEdge"/> it is the nearest cluster edge,
    /// without it the start of the cluster under the position.
    /// </summary>
    public int CharacterAtCell(double position, bool nearestEdge)
    {
        LastExaminedClusters = 0;
        if (position <= 0)
        {
            return 0;
        }

        if (position >= _cells)
        {
            return _text.Length;
        }

        if (_uniformCells)
        {
            return nearestEdge ? (int)Math.Round(position, MidpointRounding.AwayFromZero) : (int)position;
        }

        EnsureIndex();
        var scanChar = 0;
        var cell = 0;
        if (_chunkCharStarts is not null && _chunkCellStarts is not null)
        {
            var chunk = FindChunk(_chunkCellStarts, (int)position);
            scanChar = _chunkCharStarts[chunk];
            cell = _chunkCellStarts[chunk];
        }

        for (var i = scanChar; i < _text.Length;)
        {
            var length = MonoTextGrid.NextClusterLength(_text, i);
            LastExaminedClusters++;
            var width = MonoTextGrid.ClusterCellWidth(_text, i, length, cell, out var visible);
            if (visible)
            {
                if (position < cell + width)
                {
                    return nearestEdge && position - cell >= width / 2.0 ? i + length : i;
                }

                cell += width;
            }

            i += length;
        }

        return _text.Length;
    }

    public int CellForCharacter(int characterIndex)
    {
        LastExaminedClusters = 0;
        characterIndex = Math.Clamp(characterIndex, 0, _text.Length);
        if (_text.Length == 0 || characterIndex == _text.Length)
        {
            return _cells;
        }

        if (_uniformCells)
        {
            return characterIndex;
        }

        EnsureIndex();
        var chunkCharStarts = _chunkCharStarts;
        var chunkCellStarts = _chunkCellStarts;
        int scanChar;
        int cell;
        if (chunkCharStarts is not null && chunkCellStarts is not null)
        {
            var chunk = FindChunk(chunkCharStarts, characterIndex);
            scanChar = chunkCharStarts[chunk];
            cell = chunkCellStarts[chunk];
        }
        else
        {
            scanChar = 0;
            cell = 0;
        }

        for (var i = scanChar; i < _text.Length;)
        {
            var length = MonoTextGrid.NextClusterLength(_text, i);
            LastExaminedClusters++;
            if (characterIndex < i + length)
            {
                return cell;
            }

            var width = MonoTextGrid.ClusterCellWidth(_text, i, length, cell, out var visible);
            if (visible)
            {
                cell += width;
            }

            i += length;
        }

        return cell;
    }

    public void CellRangeForCharacters(int characterIndex, int length, out int startCell, out int endCell)
    {
        LastExaminedClusters = 0;
        characterIndex = Math.Clamp(characterIndex, 0, _text.Length);
        var endExclusive = length <= 0
            ? characterIndex
            : (int)Math.Min(_text.Length, (long)characterIndex + length);
        if (_text.Length == 0 || characterIndex >= _text.Length)
        {
            startCell = _cells;
            endCell = _cells;
            return;
        }

        if (_uniformCells)
        {
            startCell = characterIndex;
            endCell = endExclusive;
            return;
        }

        EnsureIndex();
        if (endExclusive <= characterIndex)
        {
            FindClusterAt(characterIndex, out _, out _, out var cellStart, out _);
            startCell = cellStart;
            endCell = cellStart;
            return;
        }

        FindClusterAt(characterIndex, out _, out _, out var start, out _);
        FindClusterAt(endExclusive - 1, out _, out _, out _, out var end);
        startCell = start;
        endCell = end;
    }

    private static bool TryAnalyzeAscii(string text, out int cells, out bool uniform)
    {
        cells = 0;
        uniform = true;
        foreach (var c in text)
        {
            if (c is >= ' ' and <= '~')
            {
                cells++;
            }
            else if (c == '\t')
            {
                uniform = false;
                cells += MonoTextGrid.TabWidth - (cells % MonoTextGrid.TabWidth);
            }
            else if (c == '\r')
            {
                uniform = false;
            }
            else
            {
                cells = 0;
                uniform = false;
                return false;
            }
        }

        return true;
    }

    private void EnsureIndex()
    {
        if (_chunkCharStarts is not null || _uniformCells || _text.Length <= ChunkChars)
        {
            return;
        }

        var charStarts = new List<int> { 0 };
        var cellStarts = new List<int> { 0 };
        var cell = 0;
        var chunkStart = 0;
        if (_asciiCells)
        {
            for (var i = 0; i < _text.Length;)
            {
                var c = _text[i];
                if (c == '\r')
                {
                    i++;
                }
                else if (c == '\t')
                {
                    cell += MonoTextGrid.TabWidth - (cell % MonoTextGrid.TabWidth);
                    i++;
                }
                else
                {
                    cell++;
                    i++;
                }

                if (i - chunkStart >= ChunkChars && i < _text.Length)
                {
                    charStarts.Add(i);
                    cellStarts.Add(cell);
                    chunkStart = i;
                }
            }
        }
        else
        {
            for (var i = 0; i < _text.Length;)
            {
                var length = MonoTextGrid.NextClusterLength(_text, i);
                var width = MonoTextGrid.ClusterCellWidth(_text, i, length, cell, out var visible);
                if (visible)
                {
                    cell += width;
                }

                i += length;
                if (i - chunkStart >= ChunkChars && i < _text.Length)
                {
                    charStarts.Add(i);
                    cellStarts.Add(cell);
                    chunkStart = i;
                }
            }
        }

        _chunkCharStarts = [.. charStarts];
        _chunkCellStarts = [.. cellStarts];
    }

    private void FindClusterAt(
        int characterIndex,
        out int clusterStart,
        out int clusterEnd,
        out int cellStart,
        out int cellEnd)
    {
        var chunkCharStarts = _chunkCharStarts;
        var chunkCellStarts = _chunkCellStarts;
        int scanChar;
        int cell;
        if (chunkCharStarts is not null && chunkCellStarts is not null)
        {
            var chunk = FindChunk(chunkCharStarts, characterIndex);
            scanChar = chunkCharStarts[chunk];
            cell = chunkCellStarts[chunk];
        }
        else
        {
            scanChar = 0;
            cell = 0;
        }

        for (var i = scanChar; i < _text.Length;)
        {
            var length = MonoTextGrid.NextClusterLength(_text, i);
            LastExaminedClusters++;
            var width = MonoTextGrid.ClusterCellWidth(_text, i, length, cell, out var visible);
            var next = cell + (visible ? width : 0);
            if (characterIndex < i + length)
            {
                clusterStart = i;
                clusterEnd = i + length;
                cellStart = cell;
                cellEnd = next;
                return;
            }

            cell = next;
            i += length;
        }

        clusterStart = _text.Length;
        clusterEnd = _text.Length;
        cellStart = cell;
        cellEnd = cell;
    }

    private static int FindChunk(int[] starts, int value)
    {
        var low = 0;
        var high = starts.Length;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (starts[middle] <= value)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return Math.Max(0, low - 1);
    }
}
