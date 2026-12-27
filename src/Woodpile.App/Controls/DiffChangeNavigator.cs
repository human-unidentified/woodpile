namespace Woodpile.App.Controls;

/// <summary>Goes through the groups of changed rows of a diff, one after the other.</summary>
internal sealed class DiffChangeNavigator
{
    // A group does not stick to the top edge: a few rows before it say where it is.
    private const int RowsAbove = 3;

    private readonly List<(int Start, int Count)> _groups = [];
    private int _current = -1;
    private double _offsetOfCurrent;

    public (int Start, int Count)? Current => _current >= 0 ? _groups[_current] : null;

    public int? CurrentStartRow => _current >= 0 ? _groups[_current].Start : null;

    public void Reset(int rowCount, Func<int, bool> isChange)
    {
        _groups.Clear();
        _current = -1;
        for (var row = 0; row < rowCount; row++)
        {
            if (!isChange(row))
            {
                continue;
            }

            var start = row;
            while (row + 1 < rowCount && isChange(row + 1))
            {
                row++;
            }

            _groups.Add((start, row - start + 1));
        }
    }

    public void Forget() => _current = -1;

    /// <summary>Keeps the current group when the row heights change, at its new scroll offset.</summary>
    public void Reanchor(double maxOffset, DiffRowLayout layout)
    {
        if (_current >= 0)
        {
            _offsetOfCurrent = OffsetOf(_current, maxOffset, layout);
        }
    }

    public double? OffsetForCurrent(double maxOffset, DiffRowLayout layout) =>
        _current >= 0 ? OffsetOf(_current, maxOffset, layout) : null;

    /// <summary>The programmatic scroll of the layout change is not a scroll of the user.</summary>
    public void AcknowledgeScroll(double offset)
    {
        if (_current >= 0)
        {
            _offsetOfCurrent = offset;
        }
    }

    /// <summary>A scroll of the user moves the start point to what is on screen.</summary>
    public void Scrolled(double offset)
    {
        if (Math.Abs(offset - _offsetOfCurrent) > 0.5)
        {
            Forget();
        }
    }

    public bool CanMove(int direction, double offset, double maxOffset, DiffRowLayout layout) =>
        Find(direction, offset, maxOffset, layout) >= 0;

    /// <returns>The scroll offset of the group, or null when there is no more group in this direction.</returns>
    public double? Move(int direction, double offset, double maxOffset, DiffRowLayout layout)
    {
        var target = Find(direction, offset, maxOffset, layout);
        if (target < 0)
        {
            return null;
        }

        _current = target;
        _offsetOfCurrent = OffsetOf(target, maxOffset, layout);
        return _offsetOfCurrent;
    }

    private int Find(int direction, double offset, double maxOffset, DiffRowLayout layout)
    {
        if (_current >= 0)
        {
            var neighbor = _current + Math.Sign(direction);
            return neighbor >= 0 && neighbor < _groups.Count ? neighbor : -1;
        }

        if (direction > 0)
        {
            // At the top, the first group counts also when it is already on screen.
            for (var i = 0; i < _groups.Count; i++)
            {
                if (offset <= 0.5 || OffsetOf(i, maxOffset, layout) > offset + 0.5)
                {
                    return i;
                }
            }

            return -1;
        }

        for (var i = _groups.Count - 1; i >= 0; i--)
        {
            if (OffsetOf(i, maxOffset, layout) < offset - 0.5)
            {
                return i;
            }
        }

        return -1;
    }

    private double OffsetOf(int group, double maxOffset, DiffRowLayout layout) =>
        Math.Clamp(layout.TopOf(Math.Max(0, _groups[group].Start - RowsAbove)), 0, Math.Max(0, maxOffset));
}
