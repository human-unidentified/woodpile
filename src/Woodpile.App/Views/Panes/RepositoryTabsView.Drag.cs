using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class RepositoryTabsView
{
    private const double DragThreshold = 6;
    private const double EdgeZone = 24;
    private const double EdgeStep = 12;

    private readonly DispatcherTimer _edgeTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private RepoTabViewModel? _pressedTab;
    private Point _pressedAt;
    private Point _pointerAt;
    private IPointer? _pointer;
    private ListBoxItem? _draggedRow;
    private TopLevel? _keyRoot;
    private bool _isDragging;

    private void InitializeDrag()
    {
        // The ListBoxItem handles the press before it reaches the list.
        TabsList.AddHandler(PointerPressedEvent, OnTabPointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        TabsList.AddHandler(PointerMovedEvent, OnTabPointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        TabsList.AddHandler(PointerReleasedEvent, OnTabPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        TabsList.AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Direct, handledEventsToo: true);
        _edgeTimer.OnTick(ScrollAtTheEdge);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        EndDrag();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnTabPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        EndDrag();
        var source = e.Source as Control;
        if (e.Pointer.Type != PointerType.Mouse
            || !e.GetCurrentPoint(TabsList).Properties.IsLeftButtonPressed
            || MainWindow.FindVisualAncestor<Button>(source) is not null
            || MainWindow.FindContextItem<RepoTabViewModel>(source, null) is not { } tab)
        {
            return;
        }

        _pressedTab = tab;
        _pressedAt = e.GetPosition(TabsList);
        _pointer = e.Pointer;
    }

    private void OnTabPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressedTab is null)
        {
            return;
        }

        if (!e.GetCurrentPoint(TabsList).Properties.IsLeftButtonPressed)
        {
            EndDrag();
            return;
        }

        _pointerAt = e.GetPosition(TabsList);
        if (!_isDragging)
        {
            if (Math.Abs(_pointerAt.X - _pressedAt.X) < DragThreshold)
            {
                return;
            }

            StartDrag(e.Pointer);
        }

        UpdateDropLine();
    }

    private void OnTabPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }

        if (!_isDragging || _pressedTab is not { } tab || DataContext is not MainWindowViewModel viewModel)
        {
            EndDrag();
            return;
        }

        var from = viewModel.Tabs.IndexOf(tab);
        var slot = TabDropRule.SlotAt(TabCenters(viewModel), e.GetPosition(TabsList).X);
        EndDrag();
        if (from >= 0)
        {
            viewModel.MoveTab(tab, TabDropRule.TargetIndex(from, slot));
            ShowTab(tab);
        }
    }

    private void StartDrag(IPointer pointer)
    {
        _isDragging = true;
        // Not the tab: its container can go away during the drag.
        pointer.Capture(TabsList);
        _draggedRow = TabsList.ContainerFromItem(_pressedTab!) as ListBoxItem;
        _draggedRow?.Classes.Add("dragging");
        _keyRoot = TopLevel.GetTopLevel(this);
        // Before the window: its Escape closes Blame and the file history.
        _keyRoot?.AddHandler(KeyDownEvent, OnDragKeyDown, RoutingStrategies.Tunnel);
        _edgeTimer.Start();
    }

    private void EndDrag()
    {
        var pointer = _isDragging ? _pointer : null;
        _edgeTimer.Stop();
        _draggedRow?.Classes.Remove("dragging");
        DropLine.IsVisible = false;
        _keyRoot?.RemoveHandler(KeyDownEvent, OnDragKeyDown);
        _keyRoot = null;
        _draggedRow = null;
        _pressedTab = null;
        _pointer = null;
        _isDragging = false;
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
        var delta = _pointerAt.X < EdgeZone ? -EdgeStep
            : _pointerAt.X > TabsList.Bounds.Width - EdgeZone ? EdgeStep
            : 0;
        if (delta != 0)
        {
            ScrollTabs(delta);
            TabsList.UpdateLayout();
            UpdateDropLine();
        }
    }

    private List<double> TabCenters(MainWindowViewModel viewModel) =>
        viewModel.Tabs
            .Select(tab => TabsList.ContainerFromItem(tab) is { } row && row.TranslatePoint(new Point(row.Bounds.Width / 2, 0), TabsList) is { } center
                ? center.X
                : double.MaxValue)
            .ToList();

    private void UpdateDropLine()
    {
        DropLine.IsVisible = false;
        if (_pressedTab is null || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var from = viewModel.Tabs.IndexOf(_pressedTab);
        var slot = TabDropRule.SlotAt(TabCenters(viewModel), _pointerAt.X);
        if (from < 0 || TabDropRule.TargetIndex(from, slot) == from)
        {
            return;
        }

        var after = slot == viewModel.Tabs.Count;
        if (TabsList.ContainerFromItem(viewModel.Tabs[after ? slot - 1 : slot]) is not { } row
            || row.TranslatePoint(new Point(after ? row.Bounds.Width : 0, 0), DropCanvas) is not { } edge)
        {
            return;
        }

        // In the gap before a tab, or right after the last one. At an end of the row the gap is outside the canvas.
        var left = edge.X + (after ? 1 : -3);
        Canvas.SetLeft(DropLine, Math.Clamp(left, 0, Math.Max(0, DropCanvas.Bounds.Width - DropLine.Width)));
        Canvas.SetTop(DropLine, edge.Y);
        DropLine.Height = row.Bounds.Height;
        DropLine.IsVisible = true;
    }
}
