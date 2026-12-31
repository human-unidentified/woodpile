using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Woodpile.App.Highlighting;

namespace Woodpile.App.Controls;

/// <summary>
/// A grapheme-aligned pixel layout for one Contents line.
/// </summary>
internal sealed class ContentsLineLayout
{
    internal const int MaxLineChars = 4096;
    private const int ChunkChars = MaxLineChars;

    /// <summary>A colored part of the drawn chunk, in UTF-16 units of the drawn text.</summary>
    internal readonly record struct ColoredDisplaySpan(int Start, int Length, ushort ScopeId);

    private readonly string _text;
    private readonly ContentsTextMeasurer _measurer;
    private readonly bool _asciiPlain;
    private double _width;
    private int _chunkCount;
    private int[]? _chunkSourceStarts;
    private double[]? _chunkPixelStarts;
    private int[]? _chunkColumns;

    public ContentsLineLayout(string text, ContentsTextMeasurer measurer)
    {
        _text = text;
        _measurer = measurer;
        if (text.Length == 0)
        {
            return;
        }

        _asciiPlain = IsAsciiPrintable(text);
        if (_asciiPlain)
        {
            BuildAscii();
        }
        else
        {
            BuildGeneral();
        }
    }

    public double Width => _width;

    public int ChunkCount => _chunkCount;

    /// <summary>The number of grapheme clusters the last lookup scanned; for bounded-scan tests.</summary>
    public int LastExaminedClusters { get; private set; }

    public void GetChunkBounds(
        int chunkIndex,
        out int sourceStart,
        out int sourceEnd,
        out double pixelStart,
        out double pixelWidth)
    {
        if (_chunkCount == 0 || chunkIndex < 0 || chunkIndex >= _chunkCount)
        {
            sourceStart = 0;
            sourceEnd = 0;
            pixelStart = 0;
            pixelWidth = 0;
            return;
        }

        if (_chunkSourceStarts is null || _chunkPixelStarts is null)
        {
            sourceStart = 0;
            sourceEnd = _text.Length;
            pixelStart = 0;
            pixelWidth = _width;
            return;
        }

        sourceStart = _chunkSourceStarts[chunkIndex];
        sourceEnd = chunkIndex + 1 < _chunkCount ? _chunkSourceStarts[chunkIndex + 1] : _text.Length;
        pixelStart = _chunkPixelStarts[chunkIndex];
        var pixelEnd = chunkIndex + 1 < _chunkCount ? _chunkPixelStarts[chunkIndex + 1] : _width;
        pixelWidth = pixelEnd - pixelStart;
    }

    public int FirstVisibleChunk(double offset)
    {
        if (_chunkCount == 0 || _chunkSourceStarts is null || _chunkPixelStarts is null)
        {
            return 0;
        }

        var low = 0;
        var high = _chunkCount;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (_chunkPixelStarts[middle] <= offset)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        var index = Math.Max(0, low - 1);
        while (index < _chunkCount)
        {
            GetChunkBounds(index, out _, out _, out var pixelStart, out var pixelWidth);
            if (pixelWidth > 0 && pixelStart + pixelWidth > offset)
            {
                break;
            }

            index++;
        }

        return index;
    }

    public string BuildChunkDisplay(int chunkIndex, out int sourceStart, out int sourceEnd) =>
        BuildChunkDisplay(chunkIndex, sourceBoundary: -1, out sourceStart, out sourceEnd, out _);

    /// <summary>
    /// Builds the drawn text of one chunk and maps source spans to ranges of that text. A span covers
    /// whole grapheme clusters, including expanded tabs and control escapes, so the shaping stays valid.
    /// </summary>
    public string BuildColoredChunkDisplay(
        int chunkIndex,
        ReadOnlySpan<SyntaxSpan> spans,
        out int sourceStart,
        out int sourceEnd,
        out List<ColoredDisplaySpan> coloredSpans)
    {
        coloredSpans = [];
        GetChunkBounds(chunkIndex, out sourceStart, out sourceEnd, out _, out _);
        if (sourceStart == sourceEnd)
        {
            return string.Empty;
        }

        if (_asciiPlain)
        {
            AddAsciiSpans(sourceStart, sourceEnd, spans, coloredSpans);
            return _text.Substring(sourceStart, sourceEnd - sourceStart);
        }

        var column = _chunkColumns is { } columns ? columns[chunkIndex] : 0;
        var display = new StringBuilder(Math.Min(4096, (sourceEnd - sourceStart + 16) * 2));
        var spanIndex = 0;
        while (spanIndex < spans.Length && spans[spanIndex].Start + spans[spanIndex].Length <= sourceStart)
        {
            spanIndex++;
        }

        for (var i = sourceStart; i < sourceEnd;)
        {
            var length = Math.Min(MonoTextGrid.NextClusterLength(_text, i), sourceEnd - i);
            var displayStart = display.Length;
            AppendCluster(_text, i, length, ref column, display);
            var displayLength = display.Length - displayStart;
            while (spanIndex < spans.Length && spans[spanIndex].Start + spans[spanIndex].Length <= i)
            {
                spanIndex++;
            }

            if (displayLength > 0 && spanIndex < spans.Length &&
                spans[spanIndex].Start < i + length &&
                spans[spanIndex].Start + spans[spanIndex].Length > i)
            {
                var scopeId = spans[spanIndex].ScopeId;
                if (coloredSpans.Count > 0 && coloredSpans[^1].ScopeId == scopeId &&
                    coloredSpans[^1].Start + coloredSpans[^1].Length == displayStart)
                {
                    coloredSpans[^1] = coloredSpans[^1] with { Length = coloredSpans[^1].Length + displayLength };
                }
                else
                {
                    coloredSpans.Add(new ColoredDisplaySpan(displayStart, displayLength, scopeId));
                }
            }

            i += length;
        }

        return display.ToString();
    }

    private void AddAsciiSpans(
        int sourceStart,
        int sourceEnd,
        ReadOnlySpan<SyntaxSpan> spans,
        List<ColoredDisplaySpan> coloredSpans)
    {
        foreach (var span in spans)
        {
            var start = Math.Max(span.Start, sourceStart);
            var end = Math.Min(span.Start + span.Length, sourceEnd);
            if (end <= start)
            {
                continue;
            }

            var displayStart = start - sourceStart;
            var length = end - start;
            if (coloredSpans.Count > 0 && coloredSpans[^1].ScopeId == span.ScopeId &&
                coloredSpans[^1].Start + coloredSpans[^1].Length == displayStart)
            {
                coloredSpans[^1] = coloredSpans[^1] with { Length = coloredSpans[^1].Length + length };
            }
            else
            {
                coloredSpans.Add(new ColoredDisplaySpan(displayStart, length, span.ScopeId));
            }
        }
    }

    public void GetRangePixels(int characterIndex, int length, out double startPixel, out double endPixel)
    {
        LastExaminedClusters = 0;
        if (_text.Length == 0 || _chunkCount == 0)
        {
            startPixel = 0;
            endPixel = 0;
            return;
        }

        characterIndex = Math.Clamp(characterIndex, 0, _text.Length);
        var endExclusive = length <= 0
            ? characterIndex
            : (int)Math.Min(_text.Length, (long)characterIndex + length);
        int startBoundary;
        if (characterIndex >= _text.Length)
        {
            startBoundary = _text.Length;
        }
        else
        {
            FindClusterAt(characterIndex, out startBoundary, out _, out _);
        }

        int endBoundary;
        if (length <= 0)
        {
            endBoundary = startBoundary;
        }
        else if (endExclusive <= 0)
        {
            endBoundary = 0;
        }
        else if (endExclusive >= _text.Length)
        {
            endBoundary = _text.Length;
        }
        else
        {
            FindClusterAt(endExclusive - 1, out _, out endBoundary, out _);
        }

        if (endBoundary < startBoundary)
        {
            endBoundary = startBoundary;
        }

        if (endBoundary == startBoundary)
        {
            startPixel = BoundaryPixel(startBoundary);
            endPixel = startPixel;
            return;
        }

        startPixel = double.PositiveInfinity;
        endPixel = double.NegativeInfinity;
        var firstChunk = FindChunkForSource(startBoundary);
        var lastChunk = FindChunkForSource(endBoundary - 1);
        for (var chunk = firstChunk; chunk <= lastChunk; chunk++)
        {
            GetChunkBounds(chunk, out var chunkStart, out var chunkEnd, out var pixelStart, out var pixelWidth);
            if (startBoundary <= chunkStart && endBoundary >= chunkEnd)
            {
                startPixel = Math.Min(startPixel, pixelStart);
                endPixel = Math.Max(endPixel, pixelStart + pixelWidth);
                continue;
            }

            var display = BuildChunkDisplay(chunk, Math.Max(startBoundary, chunkStart), out _, out _, out var displayStart);
            BuildChunkDisplay(chunk, Math.Min(endBoundary, chunkEnd), out _, out _, out var displayEnd);
            using var layout = new TextLayout(display, _measurer.Typeface, _measurer.EmSize, Brushes.Black);
            for (var i = displayStart; i < displayEnd;)
            {
                var rect = layout.HitTestTextPosition(i);
                startPixel = Math.Min(startPixel, pixelStart + Math.Min(rect.X, rect.Right));
                endPixel = Math.Max(endPixel, pixelStart + Math.Max(rect.X, rect.Right));
                i += MonoTextGrid.NextClusterLength(display, i);
            }
        }

        if (!double.IsFinite(startPixel))
        {
            startPixel = BoundaryPixel(startBoundary);
            endPixel = startPixel;
        }
    }

    /// <summary>
    /// The source index at a pixel position. With <paramref name="nearestEdge"/> it is the nearest cluster edge,
    /// without it the start of the cluster under the position.
    /// </summary>
    public int CharacterAtPixel(double x, bool nearestEdge)
    {
        if (_chunkCount == 0 || x <= 0)
        {
            return 0;
        }

        if (x >= _width)
        {
            return _text.Length;
        }

        var chunk = FirstVisibleChunk(x);
        GetChunkBounds(chunk, out _, out _, out var pixelStart, out _);
        var display = BuildMappedChunk(chunk, out var edges);
        using var layout = new TextLayout(display, _measurer.Typeface, _measurer.EmSize, Brushes.Black);
        var hit = layout.HitTestPoint(new Point(x - pixelStart, layout.Height / 2));
        var position = nearestEdge ? hit.TextPosition : hit.CharacterHit.FirstCharacterIndex;
        var after = 1;
        while (after < edges.Count - 1 && edges[after].Display <= position)
        {
            after++;
        }

        var (start, end) = (edges[after - 1], edges[after]);
        if (!nearestEdge)
        {
            return start.Source;
        }

        return position - start.Display < end.Display - position ? start.Source : end.Source;
    }

    /// <summary>
    /// Adds the pixel ranges of the source range [start, end), in order and with no overlap. Right-to-left text
    /// can give more than one range.
    /// </summary>
    public void GetSelectionRects(int start, int end, List<(double Left, double Right)> ranges)
    {
        ranges.Clear();
        if (_chunkCount == 0 || end <= start)
        {
            return;
        }

        var lastChunk = FindChunkForSource(end - 1);
        for (var chunk = FindChunkForSource(start); chunk <= lastChunk; chunk++)
        {
            GetChunkBounds(chunk, out var chunkStart, out var chunkEnd, out var pixelStart, out var pixelWidth);
            if (start <= chunkStart && end >= chunkEnd)
            {
                ranges.Add((pixelStart, pixelStart + pixelWidth));
                continue;
            }

            var display = BuildMappedChunk(chunk, out var edges);
            var displayStart = edges.FindLast(edge => edge.Source <= start || edge.Source == chunkStart).Display;
            var displayEnd = end >= chunkEnd ? display.Length : edges.Find(edge => edge.Source >= end).Display;
            if (displayEnd <= displayStart)
            {
                continue;
            }

            using var layout = new TextLayout(display, _measurer.Typeface, _measurer.EmSize, Brushes.Black);
            foreach (var rect in layout.HitTestTextRange(displayStart, displayEnd - displayStart))
            {
                ranges.Add((pixelStart + Math.Min(rect.X, rect.Right), pixelStart + Math.Max(rect.X, rect.Right)));
            }
        }

        ranges.Sort();
        for (var i = ranges.Count - 1; i > 0; i--)
        {
            if (ranges[i].Left <= ranges[i - 1].Right)
            {
                ranges[i - 1] = (ranges[i - 1].Left, Math.Max(ranges[i - 1].Right, ranges[i].Right));
                ranges.RemoveAt(i);
            }
        }
    }

    // Tabs and control characters are drawn longer than in the source.
    private string BuildMappedChunk(int chunkIndex, out List<(int Source, int Display)> edges)
    {
        GetChunkBounds(chunkIndex, out var sourceStart, out var sourceEnd, out _, out _);
        var column = _chunkColumns is { } columns ? columns[chunkIndex] : 0;
        var display = new StringBuilder(sourceEnd - sourceStart);
        edges = [(sourceStart, 0)];
        for (var i = sourceStart; i < sourceEnd;)
        {
            var length = Math.Min(MonoTextGrid.NextClusterLength(_text, i), sourceEnd - i);
            AppendCluster(_text, i, length, ref column, display);
            i += length;
            edges.Add((i, display.Length));
        }

        return display.ToString();
    }

    private void BuildAscii()
    {
        var chunks = (_text.Length + ChunkChars - 1) / ChunkChars;
        if (chunks == 1)
        {
            _chunkCount = 1;
            _width = _measurer.Measure(_text);
            return;
        }

        var sourceStarts = new int[chunks];
        var pixelStarts = new double[chunks];
        var pixel = 0.0;
        for (var chunk = 0; chunk < chunks; chunk++)
        {
            var start = chunk * ChunkChars;
            var length = Math.Min(ChunkChars, _text.Length - start);
            sourceStarts[chunk] = start;
            pixelStarts[chunk] = pixel;
            pixel += _measurer.Measure(_text.Substring(start, length));
        }

        _chunkCount = chunks;
        _width = pixel;
        _chunkSourceStarts = sourceStarts;
        _chunkPixelStarts = pixelStarts;
        _chunkColumns = new int[chunks];
    }

    private void BuildGeneral()
    {
        var starts = new List<int> { 0 };
        var pixels = new List<double> { 0 };
        var columns = new List<int> { 0 };
        var display = new StringBuilder(ChunkChars + 16);
        var cellColumn = 0;
        var pixel = 0.0;
        var chunkStart = 0;
        var i = 0;
        while (i < _text.Length)
        {
            var length = MonoTextGrid.NextClusterLength(_text, i);
            AppendCluster(_text, i, length, ref cellColumn, display);
            i += length;
            if (i - chunkStart >= ChunkChars && i < _text.Length)
            {
                pixel += _measurer.Measure(display.ToString());
                display.Clear();
                chunkStart = i;
                starts.Add(i);
                pixels.Add(pixel);
                columns.Add(cellColumn);
            }
        }

        pixel += _measurer.Measure(display.ToString());
        _chunkCount = starts.Count;
        _width = pixel;
        if (_chunkCount == 1)
        {
            return;
        }

        _chunkSourceStarts = [.. starts];
        _chunkPixelStarts = [.. pixels];
        _chunkColumns = [.. columns];
    }

    private string BuildChunkDisplay(
        int chunkIndex,
        int sourceBoundary,
        out int sourceStart,
        out int sourceEnd,
        out int displayBoundary)
    {
        GetChunkBounds(chunkIndex, out sourceStart, out sourceEnd, out _, out _);
        if (sourceStart == sourceEnd)
        {
            displayBoundary = sourceBoundary < 0 ? 0 : Math.Clamp(sourceBoundary - sourceStart, 0, sourceEnd - sourceStart);
            return string.Empty;
        }

        if (_asciiPlain)
        {
            displayBoundary = sourceBoundary < 0
                ? 0
                : Math.Clamp(sourceBoundary - sourceStart, 0, sourceEnd - sourceStart);
            return _text.Substring(sourceStart, sourceEnd - sourceStart);
        }

        var column = _chunkColumns is { } columns ? columns[chunkIndex] : 0;
        var display = new StringBuilder(Math.Min(4096, (sourceEnd - sourceStart + 16) * 2));
        displayBoundary = sourceBoundary == sourceStart ? 0 : -1;
        var i = sourceStart;
        while (i < sourceEnd)
        {
            var length = Math.Min(MonoTextGrid.NextClusterLength(_text, i), sourceEnd - i);
            AppendCluster(_text, i, length, ref column, display);
            i += length;
            if (i == sourceBoundary)
            {
                displayBoundary = display.Length;
            }
        }

        if (sourceBoundary == sourceEnd)
        {
            displayBoundary = display.Length;
        }

        if (displayBoundary < 0)
        {
            displayBoundary = display.Length;
        }

        return display.ToString();
    }

    private double BoundaryPixel(int boundary)
    {
        if (boundary <= 0)
        {
            return 0;
        }

        if (boundary >= _text.Length)
        {
            return _width;
        }

        var chunk = FindChunkForSource(boundary);
        GetChunkBounds(chunk, out var sourceStart, out var sourceEnd, out var pixelStart, out var pixelWidth);
        if (boundary == sourceStart)
        {
            return pixelStart;
        }

        if (boundary >= sourceEnd)
        {
            return pixelStart + pixelWidth;
        }

        var display = BuildChunkDisplay(chunk, boundary, out _, out _, out var displayOffset);
        if (display.Length == 0)
        {
            return pixelStart;
        }

        using var layout = new TextLayout(
            display,
            _measurer.Typeface,
            _measurer.EmSize,
            Brushes.Black);
        return pixelStart + layout.HitTestTextPosition(displayOffset).X;
    }

    private void FindClusterAt(
        int characterIndex,
        out int clusterStart,
        out int clusterEnd,
        out int chunkIndex)
    {
        if (characterIndex >= _text.Length)
        {
            chunkIndex = Math.Max(0, _chunkCount - 1);
            clusterStart = _text.Length;
            clusterEnd = _text.Length;
            return;
        }

        chunkIndex = FindChunkForSource(characterIndex);
        GetChunkBounds(chunkIndex, out var sourceStart, out var sourceEnd, out _, out _);
        for (var i = sourceStart; i < sourceEnd;)
        {
            var length = Math.Min(MonoTextGrid.NextClusterLength(_text, i), sourceEnd - i);
            LastExaminedClusters++;
            if (characterIndex < i + length)
            {
                clusterStart = i;
                clusterEnd = i + length;
                return;
            }

            i += length;
        }

        clusterStart = characterIndex;
        clusterEnd = characterIndex;
    }

    private int FindChunkForSource(int characterIndex)
    {
        if (_chunkSourceStarts is null)
        {
            return 0;
        }

        var low = 0;
        var high = _chunkCount;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (_chunkSourceStarts[middle] <= characterIndex)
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

    private static bool IsAsciiPrintable(string text)
    {
        foreach (var c in text)
        {
            if (c is < ' ' or > '~')
            {
                return false;
            }
        }

        return true;
    }

    private static void AppendCluster(string text, int index, int length, ref int cellColumn, StringBuilder display)
    {
        if (length == 1 && text[index] == '\t')
        {
            var spaces = MonoTextGrid.TabWidth - (cellColumn % MonoTextGrid.TabWidth);
            display.Append(' ', spaces);
            cellColumn += spaces;
            return;
        }

        if (length == 1 && (char.IsControl(text[index]) || text[index] is '\u2028' or '\u2029'))
        {
            display.Append("\\u");
            display.Append(((int)text[index]).ToString("X4", CultureInfo.InvariantCulture));
            cellColumn += 6;
            return;
        }

        var width = MonoTextGrid.ClusterCellWidth(text, index, length, cellColumn, out var visible);
        if (!visible)
        {
            if (Rune.TryGetRuneAt(text, index, out var rune) &&
                Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
            {
                display.Append(text, index, length);
            }

            return;
        }

        display.Append(text, index, length);
        cellColumn += width;
    }
}
