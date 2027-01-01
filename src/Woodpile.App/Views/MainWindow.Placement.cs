using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private void RestoreNormalWindowPlacement()
    {
        var normalPosition = _normalPosition;
        var normalSize = _normalSize;
        var canReportPosition = WindowPlacement.CanReportScreenPosition(this);
        Dispatcher.UIThread.Post(() =>
        {
            if (!_placementInitialized || WindowState != WindowState.Normal)
            {
                return;
            }

            var width = Math.Max(MinWidth, normalSize.Width);
            var height = Math.Max(MinHeight, normalSize.Height);
            if (canReportPosition)
            {
                Position = normalPosition;
            }

            Width = width;
            Height = height;
            if (canReportPosition)
            {
                _normalPosition = WindowPlacement.EnsureVisible(this, normalPosition, width, height);
                if (_normalPosition != Position)
                {
                    Position = _normalPosition;
                }
            }

            _normalSize = new Size(width, height);
        });
    }

    private void ApplyWindowPlacement(MainWindowViewModel viewModel)
    {
        var width = viewModel.WindowWidth ?? 1400;
        var height = viewModel.WindowHeight ?? 860;
        Width = Math.Max(MinWidth, width);
        Height = Math.Max(MinHeight, height);
        _normalSize = new Size(Width, Height);
        UpdateResponsiveSidebar();
        if (viewModel.WindowX is int x && viewModel.WindowY is int y)
        {
            _pendingPosition = new PixelPoint(x, y);
            _normalPosition = _pendingPosition.Value;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = _pendingPosition.Value;
        }
        else
        {
            _pendingPosition = null;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }

    private void ApplyPendingWindowPlacement(MainWindowViewModel viewModel)
    {
        var canReportPosition = WindowPlacement.CanReportScreenPosition(this);
        if (_pendingPosition is { } saved)
        {
            if (canReportPosition)
            {
                var target = WindowPlacement.EnsureVisible(this, saved, Width, Height);
                _normalPosition = target;
                Position = target;
            }

            _pendingPosition = null;
        }
        else if (WindowState == WindowState.Normal && canReportPosition)
        {
            _normalPosition = Position;
            _normalSize = ClientSize;
        }

        if (viewModel.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }

        if (WindowState == WindowState.Normal)
        {
            if (canReportPosition)
            {
                _normalPosition = Position;
            }

            _normalSize = ClientSize;
        }

        _placementInitialized = true;
    }

    private void SaveSessionState()
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var sidebarWidth = viewModel.SidebarWidth;
        if (viewModel.SidebarMode == SidebarMode.Pinned && SidebarBorder.IsVisible && SidebarBorder.Bounds.Width > 80)
        {
            sidebarWidth = SidebarBorder.Bounds.Width;
        }

        var historyHeight = viewModel.HistoryHeight;
        if (_currentLayout == LayoutMode.Bottom && MainContentGrid.RowDefinitions.Count >= 3)
        {
            var detailsRow = MainContentGrid.RowDefinitions[2];
            // Under Changes the row can be smaller than the height that the user set.
            var actualHeight = ChangesOverlay.IsVisible ? detailsRow.Height.Value : detailsRow.ActualHeight;
            if (actualHeight > 40)
            {
                historyHeight = actualHeight;
            }
        }

        var filesWidth = viewModel.FilesWidth;
        if (_currentLayout == LayoutMode.Bottom && DetailsInnerGrid.ColumnDefinitions.Count >= 3 && FilesBorder.Bounds.Width > 80)
        {
            filesWidth = FilesBorder.Bounds.Width;
        }

        var rightDetailsWidth = viewModel.RightDetailsWidth;
        if (_currentLayout == LayoutMode.Right && MainContentGrid.ColumnDefinitions.Count >= 3)
        {
            var actualWidth = MainContentGrid.ColumnDefinitions[2].ActualWidth;
            if (actualWidth > 80)
            {
                rightDetailsWidth = actualWidth;
            }
        }

        var rightFilesHeight = viewModel.RightFilesHeight;
        if (_currentLayout == LayoutMode.Right && DetailsInnerGrid.RowDefinitions.Count >= 3)
        {
            var actualHeight = DetailsInnerGrid.RowDefinitions[0].ActualHeight;
            if (actualHeight > 40)
            {
                rightFilesHeight = actualHeight;
            }
        }

        var offFilesWidth = viewModel.OffFilesWidth;
        if (_currentLayout == LayoutMode.Off
            && DetailsBorder.IsVisible
            && DetailsInnerGrid.ColumnDefinitions.Count >= 3
            && FilesBorder.Bounds.Width > 80)
        {
            offFilesWidth = FilesBorder.Bounds.Width;
        }

        var changesListWidth = viewModel.ChangesListWidth;
        if (ChangesOverlay.ListWidth > 150)
        {
            changesListWidth = ChangesOverlay.ListWidth;
        }

        if (HistoryHeaderGrid.ColumnDefinitions.Count >= 9
            && HistoryHeaderGrid.ColumnDefinitions[0].ActualWidth > 0
            && HistoryHeaderGrid.ColumnDefinitions[4].ActualWidth > 0
            && HistoryHeaderGrid.ColumnDefinitions[6].ActualWidth > 0
            && HistoryHeaderGrid.ColumnDefinitions[8].ActualWidth > 0)
        {
            var columns = HistoryHeaderGrid.ColumnDefinitions;
            viewModel.UpdateHistoryColumnWidths(new HistoryColumnWidths
            {
                GraphWidth = Math.Max(60, columns[0].ActualWidth),
                AuthorWidth = Math.Max(40, columns[4].ActualWidth),
                DateWidth = Math.Max(40, columns[6].ActualWidth),
                CommitWidth = Math.Max(40, columns[8].ActualWidth),
            });
        }

        if (SidebarBorder.IsVisible && SidebarBorder.Bounds.Height > 0)
        {
            viewModel.SidebarScrollOffset = Math.Max(0, SidebarScrollViewer.Offset.Y);
        }

        var canReportPosition = WindowPlacement.CanReportScreenPosition(this);
        var maximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            if (canReportPosition)
            {
                _normalPosition = Position;
            }

            _normalSize = ClientSize;
        }

        var normalWidth = _normalSize.Width > 200 ? _normalSize.Width : Width;
        var normalHeight = _normalSize.Height > 150 ? _normalSize.Height : Height;
        var savedPosition = viewModel.WindowX is int savedX && viewModel.WindowY is int savedY
            ? new PixelPoint(savedX, savedY)
            : (PixelPoint?)null;
        var position = WindowPlacement.PositionToSave(canReportPosition, _normalPosition, savedPosition);
        viewModel.SaveWindowPlacement(position?.X, position?.Y, normalWidth, normalHeight, maximized);
        viewModel.SaveLayoutSizes(sidebarWidth, historyHeight, filesWidth, rightDetailsWidth, rightFilesHeight, offFilesWidth, changesListWidth);
    }
}
