namespace Woodpile.App.Controls;

internal sealed class DiffRowLayout
{
    private readonly int _rowCount;
    private readonly double _rowHeight;
    private readonly SpecialRow[] _special;
    private readonly double _totalHeight;

    public DiffRowLayout(
        int rowCount,
        double rowHeight,
        IEnumerable<(int Row, double Height)>? specialRows = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rowCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowHeight);
        _rowCount = rowCount;
        _rowHeight = rowHeight;
        var special = specialRows is null
            ? []
            : specialRows.OrderBy(item => item.Row).ToList();
        _special = new SpecialRow[special.Count];
        var extra = 0.0;
        for (var i = 0; i < special.Count; i++)
        {
            var (row, height) = special[i];
            if (row < 0 || row >= rowCount)
            {
                throw new ArgumentOutOfRangeException(nameof(specialRows), row, "The row is outside the layout.");
            }

            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(specialRows), height, "The row height must be positive.");
            }

            var top = (row * _rowHeight) + extra;
            extra += height - _rowHeight;
            _special[i] = new SpecialRow(row, top, height, extra);
        }

        _totalHeight = (rowCount * _rowHeight) + extra;
    }

    public int RowCount => _rowCount;

    public double TotalHeight => _totalHeight;

    public double TopOf(int row)
    {
        if (row < 0 || row > _rowCount)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }

        var extra = ExtraBefore(row);
        return (row * _rowHeight) + extra;
    }

    public double HeightOf(int row)
    {
        if (row < 0 || row >= _rowCount)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }

        var index = LowerBoundRow(row);
        return index < _special.Length && _special[index].Row == row
            ? _special[index].Height
            : _rowHeight;
    }

    public int RowAt(double y)
    {
        if (_rowCount == 0 || !(y >= 0 && y < _totalHeight))
        {
            return -1;
        }

        var index = UpperBoundTop(y) - 1;
        var first = 0;
        var extra = 0.0;
        if (index >= 0)
        {
            var special = _special[index];
            if (y < TopOf(special.Row + 1))
            {
                return special.Row;
            }

            first = special.Row;
            extra = special.ExtraThrough;
        }

        var last = index + 1 < _special.Length ? _special[index + 1].Row - 1 : _rowCount - 1;
        var row = Math.Clamp((int)Math.Floor((y - extra) / _rowHeight), first, last);
        while (row > first && TopOf(row) > y)
        {
            row--;
        }

        while (row < last && TopOf(row + 1) <= y)
        {
            row++;
        }

        return row;
    }

    private double ExtraBefore(int row)
    {
        var index = LowerBoundRow(row);
        return index > 0 ? _special[index - 1].ExtraThrough : 0;
    }

    private int LowerBoundRow(int row)
    {
        var low = 0;
        var high = _special.Length;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (_special[middle].Row < row)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private int UpperBoundTop(double y)
    {
        var low = 0;
        var high = _special.Length;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (_special[middle].Top <= y)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private readonly record struct SpecialRow(int Row, double Top, double Height, double ExtraThrough);
}
