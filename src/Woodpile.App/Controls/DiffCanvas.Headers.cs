using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.App.Controls;

/// <summary>
/// The file header rows: a bar with the file name, with a gap above it from the second row on. While lines of a
/// file fill the top of the view, its bar stays there.
/// </summary>
internal sealed partial class DiffCanvas : Control
{
    private readonly Dictionary<DiffLine, (FormattedText Text, int Cut)> _headerNames = new(ReferenceEqualityComparer.Instance);
    private double _headerNameWidth;

    /// <summary>The bar that the last render kept at the top of the view, for tests.</summary>
    public (int Row, Rect Bar)? DrawnStickyHeader { get; private set; }

    private List<int> FileHeaderRows => _mode == DiffViewMode.SideBySide ? _rowHeaders : _lineHeaders;

    private DiffLine? HeaderAt(int row)
    {
        if (row < 0 || row >= RowCount())
        {
            return null;
        }

        var line = _mode == DiffViewMode.SideBySide ? _rows[row].Left : _lines[row];
        return line?.Kind == DiffLineKind.FileHeader ? line : null;
    }

    // The gap is above the bar, so the bar ends where the row ends.
    private double BarTop(int row) => _layout.TopOf(row + 1) - DiffFileHeader.Height(_fontSize);

    private (FormattedText Text, int Cut) HeaderName(DiffLine line)
    {
        EnsureThemeBrushes();
        var width = Math.Max(0, Bounds.Width - (DiffFileHeader.Inset * 2));
        if (width != _headerNameWidth)
        {
            _headerNames.Clear();
            _headerNameWidth = width;
        }

        if (!_headerNames.TryGetValue(line, out var name))
        {
            name = DiffFileHeader.Fit(DrawnText(line.Text), width, _boldTypeface, _fontSize, _foreground);
            _headerNames.Add(line, name);
        }

        return name;
    }

    private void DrawFileHeader(DrawingContext context, DiffLine line, int lineIndex, double top)
    {
        var bar = new Rect(0, top, Bounds.Width, DiffFileHeader.Height(_fontSize));
        var (name, cut) = HeaderName(line);
        DiffFileHeader.Draw(context, bar, name, _paneBackground, _borderBrush);
        // The find marks are translucent, so they can lie over the name.
        DrawFindMatches(context, line, lineIndex, DiffFileHeader.Inset, top + 1, bar.Height - 2, cut);
    }

    // The next file pushes the bar out, with the gap between them.
    private (int Row, Rect Bar)? StickyHeader()
    {
        var headers = FileHeaderRows;
        var offset = ScrollOffset;
        var row = offset > 0 ? _layout.RowAt(offset) : -1;
        if (row < 0)
        {
            return null;
        }

        var found = headers.BinarySearch(row);
        var index = found >= 0 ? found : ~found - 1;
        if (index < 0 || BarTop(headers[index]) >= offset)
        {
            return null;
        }

        var height = DiffFileHeader.Height(_fontSize);
        var top = index + 1 < headers.Count ? Math.Min(offset, _layout.TopOf(headers[index + 1]) - height) : offset;
        return (headers[index], new Rect(0, top, Bounds.Width, height));
    }

    // The height of the view that the sticky bar takes from a row at the top edge.
    private double StickyInset(int row) =>
        FileHeaderRows is [var first, ..] && row > first && HeaderAt(row) is null
            ? DiffFileHeader.Height(_fontSize)
            : 0;

    private void DrawStickyHeader(DrawingContext context)
    {
        DrawnStickyHeader = StickyHeader();
        if (DrawnStickyHeader is not { } sticky || HeaderAt(sticky.Row) is not { } line)
        {
            return;
        }

        var lineIndex = _mode == DiffViewMode.SideBySide ? FindLineIndex(line) : sticky.Row;
        DrawFileHeader(context, line, lineIndex, sticky.Bar.Y);
    }

    private bool IsOnStickyHeader(Point point) => StickyHeader() is { } sticky && sticky.Bar.Contains(point);

    // A whole page would put the first new rows under the sticky bar.
    private bool ScrollPage(Key key)
    {
        if (key is not (Key.PageUp or Key.PageDown) || FileHeaderRows.Count == 0)
        {
            return false;
        }

        var page = Math.Max(_rowHeight, ViewportHeight() - DiffFileHeader.Height(_fontSize));
        ScrollBy(key == Key.PageDown ? page : -page);
        return true;
    }

    private void DrawColumnDivider(DrawingContext context, double x, int first, int last)
    {
        var from = 0.0;
        for (var i = first; i <= last; i++)
        {
            if (HeaderAt(i) is not null)
            {
                context.DrawRectangle(_borderBrush, null, new Rect(x, from, 1, Math.Max(0, _layout.TopOf(i) - from)));
                from = _layout.TopOf(i + 1);
            }
        }

        context.DrawRectangle(_borderBrush, null, new Rect(x, from, 1, Math.Max(0, Bounds.Height - from)));
    }

    private bool ShowHeaderToolTip(Point point)
    {
        DiffLine line;
        double top;
        if (StickyHeader() is { } sticky && sticky.Bar.Contains(point))
        {
            (line, top) = (HeaderAt(sticky.Row)!, sticky.Bar.Y);
        }
        else if (RowIndexAt(point.Y) is var row && HeaderAt(row) is { } header)
        {
            (line, top) = (header, BarTop(row));
        }
        else
        {
            return false;
        }

        var name = new Rect(DiffFileHeader.Inset, top, HeaderName(line).Text.Width, DiffFileHeader.Height(_fontSize));
        if (name.Contains(point))
        {
            ShowDrawnToolTip(name, line.Text, belowStart: true);
        }
        else
        {
            CloseDrawnToolTip();
        }

        return true;
    }
}
