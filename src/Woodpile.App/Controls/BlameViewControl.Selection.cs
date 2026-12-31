using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Woodpile.App.Themes;

namespace Woodpile.App.Controls;

/// <summary>Text selection and the caret.</summary>
public sealed partial class BlameViewControl
{
    public bool HasSelection => _canvas.HasSelection;

    public string SelectedText => _canvas.SelectedText;

    public void SelectAll() => _canvas.SelectAll();

    public void ClearSelection() => _canvas.ClearSelection();

    internal Point PointOfCharacterForTests(int line, int characterIndex) =>
        _canvas.PointOfCharacter(line - 1, characterIndex);

    internal Control TextSurfaceForTests => _canvas;

    private sealed partial class BlameCanvas
    {
        private const double DragThreshold = 3;
        private readonly DiffTextSelection _selection = new();
        private readonly Func<bool> _isFocused;
        private readonly DispatcherTimer _scrollTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
        private readonly List<(double Left, double Right)> _ranges = [];
        private IBrush _textSelectionBrush = Brushes.Transparent;
        private bool _dragging;
        private bool _dragMoved;
        private Point _pressPoint;
        private Point _dragPoint;
        private double _desiredX = -1;

        public bool HasSelection => !_selection.IsEmpty;

        public string SelectedText => _selection.BuildText(_lines.Count, row => _lines[row]);

        public void SelectAll()
        {
            if (_lines.Count == 0)
            {
                return;
            }

            var last = _lines.Count - 1;
            _desiredX = -1;
            _selection.Set(DiffSide.Left, default, new DiffTextPosition(last, _lines[last].Length));
            SetCurrentLine(last);
            InvalidateVisual();
        }

        public void ClearSelection()
        {
            if (HasSelection)
            {
                _selection.Begin(DiffSide.Left, _selection.Caret);
                InvalidateVisual();
            }
        }

        public void PlaceCaret(int line, int column)
        {
            if (line < 0 || line >= _lines.Count)
            {
                return;
            }

            _desiredX = -1;
            _selection.Begin(DiffSide.Left, new DiffTextPosition(line, Math.Clamp(column, 0, _lines[line].Length)));
            InvalidateVisual();
        }

        public Point PointOfCharacter(int line, int column)
        {
            var x = _columns.TextLeft + PixelAt(line, column);
            return new Point(x, (line + 0.5) * _rowHeight);
        }

        private void ResetSelection()
        {
            _selection.Clear();
            _desiredX = -1;
            EndDrag(null);
        }

        private DiffTextPosition Caret => _selection.HasAnchor && _selection.Caret.Row == _current
            ? _selection.Caret
            : new DiffTextPosition(Math.Max(_current, 0), 0);

        // A line that cannot be laid out has no positions inside it.
        private bool IsWholeLine(int line) => _layoutFailed || _lineWidths is null || IsTooLongPlaceholder(line);

        private int ColumnAt(int line, double x, bool nearestEdge)
        {
            var length = _lines[line].Length;
            if (IsWholeLine(line))
            {
                return x < (ViewportWidth() - _columns.TextLeft) / 2 ? 0 : length;
            }

            try
            {
                var content = GetContentLine(line);
                return content.Cell is { } cell
                    ? cell.CharacterAtCell(x / _charWidth, nearestEdge)
                    : content.Pixel?.CharacterAtPixel(x, nearestEdge) ?? 0;
            }
            catch (Exception exception) when (IsRecoverableLayoutError(exception))
            {
                FailLayout(exception);
                return 0;
            }
        }

        private double PixelAt(int line, int column)
        {
            if (IsWholeLine(line))
            {
                return 0;
            }

            var content = GetContentLine(line);
            if (content.Cell is { } cell)
            {
                return cell.CellForCharacter(column) * _charWidth;
            }

            double x = 0;
            content.Pixel?.GetRangePixels(column, 0, out x, out _);
            return x;
        }

        private double TextRight() => ViewportWidth() - UiTokens.Thickness("WpScrollBarGutter").Right;

        private double TextX(double canvasX)
        {
            var offsetX = _scrollViewer?.Offset.X ?? 0;
            var right = Math.Max(_columns.TextLeft, TextRight());
            return Math.Clamp(canvasX - offsetX, _columns.TextLeft, right) - _columns.TextLeft + offsetX;
        }

        private void PressText(PointerPressedEventArgs e, int line, PointerPoint point)
        {
            var x = TextX(point.Position.X);
            var position = new DiffTextPosition(line, ColumnAt(line, x, nearestEdge: true));
            _desiredX = -1;
            if (point.Properties.IsRightButtonPressed)
            {
                if (!IsInSelection(new DiffTextPosition(line, ColumnAt(line, x, nearestEdge: false))))
                {
                    MoveCaret(position, extend: false);
                }
                else if (_showAuthorColumn)
                {
                    // The line actions of Blame act on the clicked line.
                    SetCurrentLine(line, keepSelection: true);
                }

                return;
            }

            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _current >= 0)
            {
                MoveCaret(position, extend: true);
            }
            else if (e.ClickCount >= 2)
            {
                var text = _lines[line];
                var (start, end) = e.ClickCount == 2 && !IsWholeLine(line)
                    ? TextClusters.WordRange(text, ColumnAt(line, x, nearestEdge: false))
                    : (0, text.Length);
                _selection.Set(DiffSide.Left, new DiffTextPosition(line, start), new DiffTextPosition(line, end));
                SetCurrentLine(line);
                InvalidateVisual();
            }
            else
            {
                MoveCaret(position, extend: false);
            }

            _dragging = true;
            _dragMoved = false;
            _pressPoint = point.Position;
            e.Pointer.Capture(this);
            e.Handled = true;
        }

        private bool IsInSelection(DiffTextPosition position)
        {
            if (!HasSelection)
            {
                return false;
            }

            var (first, last) = Ordered(_selection.Anchor, _selection.Caret);
            return position.CompareTo(first) >= 0 && position.CompareTo(last) < 0;
        }

        private static (DiffTextPosition First, DiffTextPosition Last) Ordered(DiffTextPosition a, DiffTextPosition b) =>
            a.CompareTo(b) <= 0 ? (a, b) : (b, a);

        private void MoveCaret(DiffTextPosition position, bool extend)
        {
            if (!extend)
            {
                _selection.Begin(DiffSide.Left, position);
            }
            else
            {
                var anchor = _selection.HasAnchor ? _selection.Anchor : Caret;
                if (anchor != position)
                {
                    anchor = SnapWholeLine(anchor, anchor.CompareTo(position) < 0);
                    position = SnapWholeLine(position, position.CompareTo(anchor) < 0);
                }

                _selection.Set(DiffSide.Left, anchor, position);
            }

            SetCurrentLine(position.Row);
            InvalidateVisual();
        }

        private DiffTextPosition SnapWholeLine(DiffTextPosition position, bool isFirst) =>
            IsWholeLine(position.Row) ? position with { Column = isFirst ? 0 : _lines[position.Row].Length } : position;

        private void DragPointer(PointerEventArgs e)
        {
            if (!_dragging || _scrollViewer is null)
            {
                return;
            }

            var position = e.GetPosition(this);
            // A small move during a double click must not change the word selection.
            if (!_dragMoved && Math.Abs(position.X - _pressPoint.X) < DragThreshold
                && Math.Abs(position.Y - _pressPoint.Y) < DragThreshold)
            {
                return;
            }

            _dragMoved = true;
            _dragPoint = e.GetPosition(_scrollViewer);
            e.Handled = true;
            DragToPointer();
            if (ScrollStep() == default)
            {
                _scrollTimer.Stop();
            }
            else
            {
                _scrollTimer.Start();
            }
        }

        private void DragToPointer()
        {
            if (_scrollViewer is null || _lines.Count == 0)
            {
                return;
            }

            var offset = _scrollViewer.Offset;
            var y = Math.Clamp(_dragPoint.Y, 0, Math.Max(0, ViewportHeight() - 1)) + offset.Y;
            var line = Math.Clamp((int)(y / _rowHeight), 0, _lines.Count - 1);
            var column = ColumnAt(line, TextX(_dragPoint.X + offset.X), nearestEdge: true);
            MoveCaret(new DiffTextPosition(line, column), extend: true);
        }

        private Vector ScrollStep()
        {
            var x = _dragPoint.X < _columns.TextLeft ? -1 : _dragPoint.X > TextRight() ? 1 : 0;
            var y = _dragPoint.Y < 0 ? -1 : _dragPoint.Y > ViewportHeight() ? 1 : 0;
            return new Vector(x * _charWidth * 4, y * _rowHeight);
        }

        private void AutoScroll()
        {
            if (!_dragging || _scrollViewer is null)
            {
                _scrollTimer.Stop();
                return;
            }

            var step = ScrollStep();
            var offset = _scrollViewer.Offset;
            _scrollViewer.Offset = new Vector(
                Math.Clamp(offset.X + step.X, 0, Math.Max(0, _scrollViewer.Extent.Width - _scrollViewer.Viewport.Width)),
                Math.Clamp(offset.Y + step.Y, 0, Math.Max(0, _scrollViewer.Extent.Height - _scrollViewer.Viewport.Height)));
            DragToPointer();
        }

        private void EndDrag(IPointer? pointer)
        {
            _scrollTimer.Stop();
            if (_dragging)
            {
                _dragging = false;
                pointer?.Capture(null);
            }
        }

        private bool HandleTextKey(KeyEventArgs e)
        {
            var platform = Shortcuts.PlatformModifier;
            var extend = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            var modifiers = e.KeyModifiers & ~KeyModifiers.Shift;
            var caret = Caret;
            var text = _lines[caret.Row];
            var last = _lines.Count - 1;
            var page = BlameLayout.PageLines(ViewportHeight(), _rowHeight);
            DiffTextPosition target;
            var vertical = false;
            switch (e.Key)
            {
                case Key.Escape when e.KeyModifiers == KeyModifiers.None && HasSelection:
                    ClearSelection();
                    return true;
                case Key.A when e.KeyModifiers == platform:
                    SelectAll();
                    return true;
                case Key.Left or Key.Right when modifiers == KeyModifiers.None || modifiers == platform:
                    var forward = e.Key == Key.Right;
                    if (!extend && modifiers == KeyModifiers.None && HasSelection)
                    {
                        var (first, end) = Ordered(_selection.Anchor, _selection.Caret);
                        target = forward ? end : first;
                    }
                    else
                    {
                        target = _current < 0 ? default : Step(caret, forward, word: modifiers == platform);
                    }

                    break;
                case Key.Home when modifiers == KeyModifiers.None || modifiers == platform:
                    target = modifiers == platform ? default : new DiffTextPosition(caret.Row, 0);
                    break;
                case Key.End when modifiers == KeyModifiers.None || modifiers == platform:
                    var row = modifiers == platform ? last : caret.Row;
                    target = new DiffTextPosition(row, _lines[row].Length);
                    break;
                case Key.Up or Key.Down or Key.PageUp or Key.PageDown:
                    var delta = e.Key switch { Key.Up => -1, Key.Down => 1, Key.PageUp => -page, _ => page };
                    var line = Math.Clamp(_current + delta, 0, last);
                    if (_desiredX < 0)
                    {
                        _desiredX = PixelAt(caret.Row, Math.Min(caret.Column, text.Length));
                    }

                    target = new DiffTextPosition(line, ColumnAt(line, _desiredX, nearestEdge: true));
                    vertical = true;
                    break;
                case Key.Enter:
                    return true;
                default:
                    return false;
            }

            if (!vertical)
            {
                _desiredX = -1;
            }

            MoveCaret(target, extend);
            RevealCurrent();
            // Up and Down without Shift keep the horizontal scroll position.
            if (!vertical || extend)
            {
                RevealCaret();
            }

            return true;
        }

        private DiffTextPosition Step(DiffTextPosition caret, bool forward, bool word)
        {
            var text = _lines[caret.Row];
            var column = Math.Min(caret.Column, text.Length);
            if (forward)
            {
                if (column >= text.Length)
                {
                    return caret.Row < _lines.Count - 1 ? new DiffTextPosition(caret.Row + 1, 0) : caret;
                }

                var next = IsWholeLine(caret.Row) ? text.Length
                    : word ? TextClusters.NextWord(text, column)
                    : TextClusters.Next(text, column);
                return caret with { Column = next };
            }

            if (column == 0)
            {
                return caret.Row > 0 ? new DiffTextPosition(caret.Row - 1, _lines[caret.Row - 1].Length) : caret;
            }

            var previous = IsWholeLine(caret.Row) ? 0
                : word ? TextClusters.PreviousWord(text, column)
                : TextClusters.Previous(text, column);
            return caret with { Column = previous };
        }

        private void RevealCaret()
        {
            if (_scrollViewer is null || _current < 0 || IsWholeLine(_current))
            {
                return;
            }

            var x = PixelAt(_current, Caret.Column);
            InvalidateMeasure();
            _scrollViewer.UpdateLayout();
            var width = TextRight() - _columns.TextLeft;
            if (width <= 0)
            {
                return;
            }

            var margin = Math.Min(_charWidth * 2, width / 4);
            var offset = _scrollViewer.Offset.X;
            offset = Math.Min(offset, x - margin);
            offset = Math.Max(offset, x - width + margin);
            offset = Math.Clamp(offset, 0, Math.Max(0, _scrollViewer.Extent.Width - _scrollViewer.Viewport.Width));
            _scrollViewer.Offset = new Vector(offset, _scrollViewer.Offset.Y);
        }

        private void DrawSelection(DrawingContext context, int line, double offsetX, double available)
        {
            if (_selection.RowRange(line, _lines[line].Length) is not { } range)
            {
                return;
            }

            var (start, end) = range;

            var y = line * _rowHeight;
            var left = _columns.TextLeft;
            if (IsWholeLine(line))
            {
                if (end > start || _selection.ContinuesAfter(line))
                {
                    context.DrawRectangle(_textSelectionBrush, null, new Rect(left + offsetX, y, available, _rowHeight));
                }

                return;
            }

            var content = GetContentLine(line);
            _ranges.Clear();
            if (content.Cell is { } cell)
            {
                if (end > start)
                {
                    _ranges.Add((cell.CellForCharacter(start) * _charWidth, cell.CellForCharacter(end) * _charWidth));
                }
            }
            else
            {
                content.Pixel?.GetSelectionRects(start, end, _ranges);
            }

            // The line break is part of the selection.
            if (_selection.ContinuesAfter(line))
            {
                var width = content.Cell is { } cells ? cells.Cells * _charWidth : content.Pixel?.Width ?? 0;
                _ranges.Add((width, width + _charWidth));
            }

            foreach (var (from, to) in _ranges)
            {
                context.DrawRectangle(_textSelectionBrush, null, new Rect(left + from, y, to - from, _rowHeight));
            }
        }

        private void DrawCaret(DrawingContext context, int line)
        {
            if (line != _current || IsWholeLine(line) || !_isFocused())
            {
                return;
            }

            var x = _columns.TextLeft + PixelAt(line, Math.Min(Caret.Column, _lines[line].Length));
            context.DrawRectangle(_foreground, null, new Rect(x, (line * _rowHeight) + 2, 1, _rowHeight - 4));
        }
    }
}
