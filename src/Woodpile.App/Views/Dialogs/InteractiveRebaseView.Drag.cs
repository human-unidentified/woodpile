using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class InteractiveRebaseView
{
    private const double DragThreshold = 6;
    private const double EdgeZone = 24;
    private const double EdgeStep = 12;

    private readonly DispatcherTimer _edgeTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private RebaseListItem? _pressedItem;
    private Point _pressedAt;
    private Point _pointerAt;
    private IPointer? _pointer;
    private TopLevel? _keyRoot;
    private bool _isDragging;

    private void InitializeDrag()
    {
        // The ListBoxItem handles the press before it reaches the list.
        RowsList.AddHandler(PointerPressedEvent, OnRowPointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        RowsList.AddHandler(PointerMovedEvent, OnRowPointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        RowsList.AddHandler(PointerReleasedEvent, OnRowPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        RowsList.AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Direct, handledEventsToo: true);
        // The mouse wheel moves the rows under a pointer that does not move.
        RowsList.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => UpdateDrag());
        _edgeTimer.OnTick(ScrollAtTheEdge);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        EndDrag();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        EndDrag();
        var source = e.Source as Visual;
        if (e.Pointer.Type != PointerType.Mouse
            || !e.GetCurrentPoint(RowsList).Properties.IsLeftButtonPressed
            || source?.FindAncestorOfType<Button>(includeSelf: true) is not null
            || source?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not RebaseListItem item)
        {
            return;
        }

        _pressedItem = item;
        _pressedAt = e.GetPosition(RowsList);
        _pointer = e.Pointer;
    }

    private void OnRowPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressedItem is null)
        {
            return;
        }

        if (!e.GetCurrentPoint(RowsList).Properties.IsLeftButtonPressed)
        {
            EndDrag();
            return;
        }

        _pointerAt = e.GetPosition(RowsList);
        if (!_isDragging)
        {
            if (Math.Abs(_pointerAt.Y - _pressedAt.Y) < DragThreshold)
            {
                return;
            }

            StartDrag(e.Pointer);
        }

        UpdateDrag();
    }

    private void OnRowPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }

        var dragged = _isDragging ? _pressedItem : null;
        _pointerAt = e.GetPosition(RowsList);
        var drop = dragged is null ? null : FindDrop(RowBounds(), dragged);
        EndDrag();
        if (dragged is not null && drop is { } place)
        {
            _viewModel?.Drop(dragged, place);
        }
    }

    private void StartDrag(IPointer pointer)
    {
        _isDragging = true;
        // Not the row: its container can go away during the drag.
        pointer.Capture(RowsList);
        // A tooltip would cover the mark of the drop.
        ToolTip.SetServiceEnabled(RowsList, false);
        _keyRoot = TopLevel.GetTopLevel(this);
        // Before the window: its Escape closes it.
        _keyRoot?.AddHandler(KeyDownEvent, OnDragKeyDown, RoutingStrategies.Tunnel);
        _edgeTimer.Start();
    }

    private void EndDrag()
    {
        var pointer = _isDragging ? _pointer : null;
        _edgeTimer.Stop();
        _keyRoot?.RemoveHandler(KeyDownEvent, OnDragKeyDown);
        _keyRoot = null;
        _pressedItem = null;
        _pointer = null;
        _isDragging = false;
        RowsList.ClearValue(ToolTip.ServiceEnabledProperty);
        foreach (var row in RowsList.GetRealizedContainers())
        {
            row.Classes.Remove("dragging");
        }

        DropLine.IsVisible = false;
        DropFrame.IsVisible = false;
        // Last: it raises PointerCaptureLost, which comes back here.
        pointer?.Capture(null);
    }

    private void OnDragKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            EndDrag();
        }
    }

    private void ScrollAtTheEdge()
    {
        var delta = _pointerAt.Y < EdgeZone ? -EdgeStep
            : _pointerAt.Y > RowsList.Bounds.Height - EdgeZone ? EdgeStep
            : 0;
        if (delta != 0 && RowsList.FindDescendantOfType<ScrollViewer>() is { } scroll)
        {
            scroll.Offset = scroll.Offset.WithY(Math.Clamp(scroll.Offset.Y + delta, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
            RowsList.UpdateLayout();
            UpdateDrag();
        }
    }

    private List<RebaseRowBounds> RowBounds()
    {
        var rows = new List<RebaseRowBounds>();
        foreach (var item in _viewModel?.Items ?? [])
        {
            if (RowsList.ContainerFromItem(item) is { IsVisible: true } row
                && row.TranslatePoint(default, RowsList) is { } top
                && top.Y + row.Bounds.Height > 0
                && top.Y < RowsList.Bounds.Height)
            {
                rows.Add(new RebaseRowBounds(item, top.Y, top.Y + row.Bounds.Height));
            }
        }

        return rows;
    }

    // A release outside the list cancels, so nothing changes at a place that shows no mark.
    private RebaseDrop? FindDrop(List<RebaseRowBounds> rows, RebaseListItem dragged) =>
        new Rect(RowsList.Bounds.Size).Contains(_pointerAt) ? RebaseDropRule.Find(rows, dragged, _pointerAt.Y) : null;

    private void UpdateDrag()
    {
        if (!_isDragging || _pressedItem is not { } dragged)
        {
            return;
        }

        // A container can show another commit after a scroll.
        foreach (var row in RowsList.GetRealizedContainers())
        {
            row.Classes.Set("dragging", row.DataContext is RebaseListItem item
                && (dragged.IsMember ? item == dragged : item.RowIndex == dragged.RowIndex));
        }

        var rows = RowBounds();
        var drop = FindDrop(rows, dragged);
        DropLine.IsVisible = false;
        DropFrame.IsVisible = false;
        if (drop is not { } place || RowsList.TranslatePoint(default, DropCanvas) is not { } origin)
        {
            return;
        }

        var block = rows.Where(row => row.Item.RowIndex == place.Index).ToList();
        if (place.Kind == RebaseDropKind.Into)
        {
            Show(DropFrame, block[0].Top, block[^1].Bottom - block[0].Top);
            return;
        }

        // Before the first line of the slot, or after the last line of the row above.
        var edge = block.Count > 0 ? block[0].Top : rows.Last(row => row.Item.RowIndex < place.Index).Bottom;
        Show(DropLine, Math.Clamp(edge - 1, 0, Math.Max(0, RowsList.Bounds.Height - DropLine.Height)), DropLine.Height);

        void Show(Control mark, double top, double height)
        {
            // As wide as the rows, which leave room for the scroll bar.
            Canvas.SetLeft(mark, origin.X + RowsList.Padding.Left);
            Canvas.SetTop(mark, origin.Y + top);
            mark.Width = Math.Max(0, RowsList.Bounds.Width - RowsList.Padding.Left - RowsList.Padding.Right);
            mark.Height = height;
            mark.IsVisible = true;
        }
    }
}
