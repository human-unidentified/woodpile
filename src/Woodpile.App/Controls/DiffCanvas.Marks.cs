using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.App.Controls;

internal sealed partial class DiffCanvas
{
    public event EventHandler? RowsChanged;

    public double TotalHeight => _layout.TotalHeight;

    /// <summary>The vertical places of the runs of added or removed lines, in the coordinates of the canvas.</summary>
    public IEnumerable<(double Top, double Bottom)> ChangeRuns(DiffLineKind kind)
    {
        var count = RowCount();
        for (var row = 0; row < count; row++)
        {
            if (!HasLine(row, kind))
            {
                continue;
            }

            var start = row;
            while (row + 1 < count && HasLine(row + 1, kind))
            {
                row++;
            }

            yield return (_layout.TopOf(start), _layout.TopOf(row + 1));
        }
    }

    private bool HasLine(int row, DiffLineKind kind) => _mode == DiffViewMode.SideBySide
        ? (kind == DiffLineKind.Removed ? _rows[row].Left : _rows[row].Right)?.Kind == kind
        : _lines[row].Kind == kind;
}
