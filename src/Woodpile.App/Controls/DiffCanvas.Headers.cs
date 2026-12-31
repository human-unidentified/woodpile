using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.App.Controls;

/// <summary>The file header rows: a bar with the file name, with a gap above it from the second row on.</summary>
internal sealed partial class DiffCanvas : Control
{
    private readonly Dictionary<DiffLine, (FormattedText Text, int Cut)> _headerNames = new(ReferenceEqualityComparer.Instance);
    private double _headerNameWidth;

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
        var row = RowIndexAt(point.Y);
        if (HeaderAt(row) is not { } line)
        {
            return false;
        }

        var name = new Rect(
            DiffFileHeader.Inset,
            BarTop(row),
            HeaderName(line).Text.Width,
            DiffFileHeader.Height(_fontSize));
        if (!name.Contains(point))
        {
            return false;
        }

        ShowDrawnToolTip(name, line.Text, belowStart: true);
        return true;
    }
}
