using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.App.Controls;

internal sealed partial class DiffCanvas : Control
{
    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // The row and the hunk buttons under the sticky bar are not on screen.
        if (IsOnStickyHeader(e.GetPosition(this)))
        {
            Focus();
            e.Handled = true;
            return;
        }

        if (!_selectsLines)
        {
            PressText(e);
            return;
        }

        if (_mode != DiffViewMode.Inline)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (_showHunkButtons)
        {
            foreach (var target in _hunkHitTargets)
            {
                if (!target.Rect.Contains(point))
                {
                    continue;
                }

                e.Handled = true;
                if (BlockedReason(target) is not null)
                {
                    return;
                }

                if (target.IsDiscard)
                {
                    DiscardHunkRequested?.Invoke(this, target.Hunk);
                }
                else
                {
                    StageHunkRequested?.Invoke(this, target.Hunk);
                }

                return;
            }
        }

        var index = RowIndexAt(point.Y);
        if (index < 0 || HeaderAt(index) is not null)
        {
            return;
        }

        Focus();
        if (e.KeyModifiers.HasFlag(Shortcuts.PlatformModifier))
        {
            _selection.Toggle(index);
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            var anchor = _selection.Anchor >= 0 ? _selection.Anchor : index;
            _selection.SetRange(anchor, index);
        }
        else
        {
            _selection.SetSingle(index);
        }

        _dragging = true;
        e.Pointer.Capture(this);
        e.Handled = true;
        NotifySelectionChanged();
    }

    private void UpdateDrawnToolTip(Point point)
    {
        if (ShowHeaderToolTip(point))
        {
            return;
        }

        if (_showHunkButtons && _mode == DiffViewMode.Inline)
        {
            foreach (var target in _hunkHitTargets)
            {
                if (!target.Rect.Contains(point) || BlockedReason(target) is not { } reason)
                {
                    continue;
                }

                ShowDrawnToolTip(target.Rect, reason, belowStart: false);
                return;
            }
        }

        CloseDrawnToolTip();
    }

    private void ShowDrawnToolTip(Rect rect, string text, bool belowStart)
    {
        if (_toolTipRect == rect)
        {
            return;
        }

        CloseDrawnToolTip();
        _toolTipRect = rect;
        _toolTipBelowStart = belowStart;
        ToolTip.SetTip(this, text);
        ToolTip.SetIsOpen(this, true);
    }

    private string? BlockedReason(HunkHitTarget target) =>
        _hunkActionsBlockedReason ?? (target.IsDiscard ? _discardHunkBlockedReason : null);

    private void CloseDrawnToolTip()
    {
        _toolTipRect = default;
        ToolTip.SetIsOpen(this, false);
        ToolTip.SetTip(this, null);
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging)
        {
            UpdateDrawnToolTip(e.GetPosition(this));
            return;
        }

        if (!_selectsLines)
        {
            var textPoint = e.GetPosition(this);
            var row = DragTargetIndex(textPoint.Y);
            if (row >= 0)
            {
                var before = _textSelection.Caret;
                _textSelection.Extend(PositionAt(row, textPoint.X, _textSelection.Side));
                if (_textSelection.Caret != before)
                {
                    InvalidateVisual();
                }

                e.Handled = true;
            }

            return;
        }

        if (_mode != DiffViewMode.Inline)
        {
            return;
        }

        var target = DragTargetIndex(e.GetPosition(this).Y);
        if (target < 0)
        {
            return;
        }

        var anchor = _selection.Anchor >= 0 ? _selection.Anchor : target;
        _selection.SetRange(anchor, target);
        NotifySelectionChanged();
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _lines.Count == 0)
        {
            return;
        }

        if (e.KeyModifiers == KeyModifiers.None && ScrollPage(e.Key))
        {
            e.Handled = true;
            return;
        }

        if (!_selectsLines)
        {
            OnTextKeyDown(e);
            return;
        }

        if (_mode != DiffViewMode.Inline)
        {
            return;
        }

        var modifiers = e.KeyModifiers;
        var platform = Shortcuts.PlatformModifier;
        if (modifiers == platform && e.Key == Key.A)
        {
            _selection.SelectAll(_lines.Count);
            NotifySelectionChanged();
            e.Handled = true;
            return;
        }

        if (modifiers == platform && e.Key == Key.C)
        {
            if (_selection.Count == 0)
            {
                return;
            }

            e.Handled = true;
            _ = CopyToClipboardAsync(DiffSelection.BuildCopyText(_lines, _selection.Indexes));
            return;
        }

        if (modifiers == KeyModifiers.None && e.Key == Key.Escape)
        {
            if (_selection.Count == 0)
            {
                return;
            }

            _selection.Clear();
            NotifySelectionChanged();
            e.Handled = true;
            return;
        }

        if (modifiers == KeyModifiers.None && e.Key == Key.Enter)
        {
            if (_selection.Count == 0)
            {
                return;
            }

            e.Handled = true;
            StageSelectedLinesRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (modifiers is KeyModifiers.None or KeyModifiers.Shift && e.Key is Key.Up or Key.Down)
        {
            MoveCaret(e.Key == Key.Down ? 1 : -1, modifiers == KeyModifiers.Shift);
            e.Handled = true;
        }
    }

    private void MoveCaret(int delta, bool extend)
    {
        var count = _lines.Count;
        if (count == 0)
        {
            return;
        }

        var current = _selection.Caret;
        var target = current < 0
            ? (delta > 0 ? 0 : count - 1)
            : Math.Clamp(current + delta, 0, count - 1);
        while (HeaderAt(target) is not null)
        {
            target += delta;
        }

        if (target < 0 || target >= count)
        {
            return;
        }

        if (extend)
        {
            var anchor = _selection.Anchor >= 0
                ? _selection.Anchor
                : current >= 0 ? current : target;
            _selection.SetRange(anchor, target);
        }
        else
        {
            _selection.SetSingle(target);
        }

        NotifySelectionChanged();
        ScrollIndexIntoView(target);
    }

    private void ScrollIndexIntoView(int index)
    {
        if (_scrollViewer is null || index < 0)
        {
            return;
        }

        var viewport = _scrollViewer.Viewport.Height;
        if (viewport <= 0)
        {
            return;
        }

        var top = _layout.TopOf(index) - StickyInset(index);
        var bottom = _layout.TopOf(index) + _layout.HeightOf(index);
        var offset = _scrollViewer.Offset;
        var y = offset.Y;
        if (top < y)
        {
            y = top;
        }
        else if (bottom > y + viewport)
        {
            y = bottom - viewport;
        }
        else
        {
            return;
        }

        var max = Math.Max(0, _scrollViewer.Extent.Height - viewport);
        _scrollAnchor = null;
        _scrollViewer.Offset = new Vector(offset.X, Math.Clamp(y, 0, max));
    }

    private int RowIndexAt(double y) => _layout.RowAt(y);

    private ContextMenu BuildContextMenu()
    {
        var gesture = Shortcuts.PlatformModifier;
        _copyItem = new MenuItem { Header = "Copy", InputGesture = new KeyGesture(Key.C, gesture) };
        _copyItem.Click += (_, _) => _ = CopyToClipboardAsync(SelectedText());
        var selectAll = new MenuItem { Header = "Select all", InputGesture = new KeyGesture(Key.A, gesture) };
        selectAll.Click += (_, _) => SelectAll();
        var menu = new ContextMenu { ItemsSource = new[] { _copyItem, selectAll } };
        ToolTip.SetShowOnDisabled(_copyItem, true);
        menu.Opening += (_, _) =>
        {
            _copyItem.IsEnabled = !_textSelection.IsEmpty;
            ToolTip.SetTip(_copyItem, _copyItem.IsEnabled ? null : "Select text first.");
        };
        return menu;
    }

    private string SelectedText() => _selectsLines
        ? DiffSelection.BuildCopyText(_lines, _selection.Indexes)
        : _textSelection.BuildText(RowCount(), row => TextAt(row, _textSelection.Side, forCopy: true));

    private void SelectAll()
    {
        if (_selectsLines)
        {
            _selection.SelectAll(_lines.Count);
            NotifySelectionChanged();
            return;
        }

        var side = _textSelection.HasAnchor
            ? _textSelection.Side
            : _mode == DiffViewMode.SideBySide ? DiffSide.Right : DiffSide.Left;
        _textSelection.SelectAll(side, RowCount());
        InvalidateVisual();
    }

    private void OnTextKeyDown(KeyEventArgs e)
    {
        var platform = Shortcuts.PlatformModifier;
        if (e.KeyModifiers == platform && e.Key == Key.A)
        {
            SelectAll();
            e.Handled = true;
        }
        else if (e.KeyModifiers == platform && e.Key == Key.C && !_textSelection.IsEmpty)
        {
            e.Handled = true;
            _ = CopyToClipboardAsync(SelectedText());
        }
        else if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Escape && !_textSelection.IsEmpty)
        {
            _textSelection.Clear();
            InvalidateVisual();
            e.Handled = true;
        }
    }

    private void PressText(PointerPressedEventArgs e)
    {
        var point = e.GetPosition(this);
        var row = RowIndexAt(point.Y);
        if (row < 0)
        {
            return;
        }

        Focus();
        var side = _mode == DiffViewMode.SideBySide ? DiffTextSelection.SideAt(point.X, Bounds.Width) : DiffSide.Left;
        if (_textSelection.HasAnchor && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            _textSelection.Extend(PositionAt(row, point.X, _textSelection.Side));
        }
        else if (e.ClickCount >= 2)
        {
            var text = TextAt(row, side) ?? string.Empty;
            text = text[..DiffTextSelection.ContentLength(text)];
            if (e.ClickCount == 2)
            {
                var column = DiffTextSelection.CharAt(
                    point.X,
                    TextOrigin(row, side),
                    CharWidth,
                    DiffTextSelection.DisplayColumn(text, text.Length));
                var index = DiffTextSelection.CharIndexAtColumn(text, column);
                var (start, end) = DiffTextSelection.WordRange(text, index);
                _textSelection.Set(side, new DiffTextPosition(row, start), new DiffTextPosition(row, end));
            }
            else
            {
                _textSelection.Set(side, new DiffTextPosition(row, 0), new DiffTextPosition(row, text.Length));
            }
        }
        else
        {
            _textSelection.Begin(side, PositionAt(row, point.X, side));
        }

        _dragging = true;
        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    private DiffTextPosition PositionAt(int row, double x, DiffSide side)
    {
        var text = TextAt(row, side) ?? string.Empty;
        return new DiffTextPosition(row, DiffTextSelection.IndexAt(text, x, TextOrigin(row, side), CharWidth));
    }

    private bool IsFullWidthRow(int row) =>
        _mode == DiffViewMode.SideBySide
        && row >= 0
        && row < _rows.Count
        && _rows[row].Left?.Kind is DiffLineKind.HunkHeader or DiffLineKind.FileHeader or DiffLineKind.Message;

    private double TextOrigin(int row, DiffSide side) =>
        DiffSideLayout.TextOrigin(
            side,
            _mode == DiffViewMode.SideBySide,
            IsFullWidthRow(row),
            Bounds.Width,
            _textLeft,
            _sideTextLeft);

    private string? TextAt(int row, DiffSide? side, bool forCopy = false)
    {
        DiffSideLayout.Validate(side);
        DiffLine? line;
        if (_mode == DiffViewMode.SideBySide)
        {
            if (row < 0 || row >= _rows.Count)
            {
                return null;
            }

            var pair = _rows[row];
            line = DiffSideLayout.PickLine(side, IsFullWidthRow(row), pair.Left, pair.Right);
        }
        else
        {
            line = row >= 0 && row < _lines.Count ? _lines[row] : null;
        }

        if (line is null
            || line.Kind is DiffLineKind.Message or DiffLineKind.FileHeader
            || (forCopy && line.Kind == DiffLineKind.HunkHeader))
        {
            return null;
        }

        return line.Text;
    }

    private void DrawTextSelection(DrawingContext context, int row, DiffSide? side, double textLeft, double y)
    {
        DiffSideLayout.Validate(side);
        if (_selectsLines
            || (side is { } sideValue && sideValue != _textSelection.Side)
            || !_textSelection.Covers(row))
        {
            return;
        }

        if (TextAt(row, side) is not { } text
            || _textSelection.RowRange(row, DiffTextSelection.ContentLength(text)) is not { } range)
        {
            return;
        }

        var charWidth = CharWidth;
        var startColumn = DiffTextSelection.DisplayColumn(text, range.Start);
        var endColumn = DiffTextSelection.DisplayColumn(text, range.End);
        var lineBreak = _textSelection.ContinuesAfter(row) ? charWidth : 0;
        var width = ((endColumn - startColumn) * charWidth) + lineBreak;
        if (width <= 0)
        {
            return;
        }

        context.DrawRectangle(
            _selectionBackground,
            null,
            new Rect(textLeft + (startColumn * charWidth), y, width, _layout.HeightOf(row)));
    }

    private int RowCount() => _mode == DiffViewMode.SideBySide ? _rows.Count : _lines.Count;

    private int DragTargetIndex(double y)
    {
        var count = _layout.RowCount;
        if (count == 0)
        {
            return -1;
        }

        var viewport = ViewportHeight();
        if (_scrollViewer is not null && viewport > 0)
        {
            var offset = _scrollViewer.Offset.Y;
            var top = StickyHeader()?.Bar.Bottom ?? offset;
            if (y < top)
            {
                ScrollBy(-_layout.HeightOf(RowAtClamped(top)));
                return RowAtClamped(StickyHeader()?.Bar.Bottom ?? _scrollViewer.Offset.Y);
            }

            if (y >= offset + viewport)
            {
                ScrollBy(_layout.HeightOf(BottomRow(offset + viewport)));
                return BottomRow(_scrollViewer.Offset.Y + viewport);
            }
        }

        return RowAtClamped(y);
    }

    private int RowAtClamped(double y)
    {
        if (y < 0)
        {
            return 0;
        }

        return y >= _layout.TotalHeight ? _layout.RowCount - 1 : _layout.RowAt(y);
    }

    private int BottomRow(double y)
    {
        if (y <= 0)
        {
            return 0;
        }

        if (y >= _layout.TotalHeight)
        {
            return _layout.RowCount - 1;
        }

        var row = _layout.RowAt(y);
        return y > _layout.TopOf(row) ? row : Math.Max(0, row - 1);
    }

    private void ScrollBy(double delta)
    {
        if (_scrollViewer is null)
        {
            return;
        }

        var offset = _scrollViewer.Offset;
        var max = Math.Max(0, _scrollViewer.Extent.Height - _scrollViewer.Viewport.Height);
        _scrollAnchor = null;
        _scrollViewer.Offset = new Vector(offset.X, Math.Clamp(offset.Y + delta, 0, max));
    }

    private void NotifySelectionChanged()
    {
        var indexes = _selection.Indexes;
        if (_selectedIndexes.SequenceEqual(indexes))
        {
            return;
        }

        _selectedIndexes = indexes;
        InvalidateVisual();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task CopyToClipboardAsync(string text) =>
        await ClipboardCopy.TrySetTextAsync(this, text);
}
