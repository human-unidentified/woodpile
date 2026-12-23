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
        Dispatcher.UIThread.Post(() =>
        {
            if (!_placementInitialized || WindowState != WindowState.Normal)
            {
                return;
            }

            var width = Math.Max(MinWidth, normalSize.Width);
            var height = Math.Max(MinHeight, normalSize.Height);
            Position = normalPosition;
            Width = width;
            Height = height;
            _normalPosition = WindowPlacement.EnsureVisible(this, normalPosition, width, height);
            _normalSize = new Size(width, height);
            if (_normalPosition != Position)
            {
                Position = _normalPosition;
            }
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
        if (_pendingPosition is { } saved)
        {
            var target = WindowPlacement.EnsureVisible(this, saved, Width, Height);
            _normalPosition = target;
            Position = target;
            _pendingPosition = null;
        }
        else if (WindowState == WindowState.Normal)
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
            _normalPosition = Position;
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
        if (viewModel.SidebarMode == "Pinned" && SidebarBorder.IsVisible && SidebarBorder.Bounds.Width > 80)
        {
            sidebarWidth = SidebarBorder.Bounds.Width;
        }

        var historyHeight = viewModel.HistoryHeight;
        if (_currentLayout == "Bottom" && MainContentGrid.RowDefinitions.Count >= 3)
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
        if (_currentLayout == "Bottom" && DetailsInnerGrid.ColumnDefinitions.Count >= 3 && FilesBorder.Bounds.Width > 80)
        {
            filesWidth = FilesBorder.Bounds.Width;
        }

        var rightDetailsWidth = viewModel.RightDetailsWidth;
        if (_currentLayout == "Right" && MainContentGrid.ColumnDefinitions.Count >= 3)
        {
            var actualWidth = MainContentGrid.ColumnDefinitions[2].ActualWidth;
            if (actualWidth > 80)
            {
                rightDetailsWidth = actualWidth;
            }
        }

        var rightFilesHeight = viewModel.RightFilesHeight;
        if (_currentLayout == "Right" && DetailsInnerGrid.RowDefinitions.Count >= 3)
        {
            var actualHeight = DetailsInnerGrid.RowDefinitions[0].ActualHeight;
            if (actualHeight > 40)
            {
                rightFilesHeight = actualHeight;
            }
        }

        var offFilesWidth = viewModel.OffFilesWidth;
        if (_currentLayout == "Off"
            && DetailsBorder.IsVisible
            && DetailsInnerGrid.ColumnDefinitions.Count >= 3
            && FilesBorder.Bounds.Width > 80)
        {
            offFilesWidth = FilesBorder.Bounds.Width;
        }

        var changesListWidth = viewModel.ChangesListWidth;
        if (ChangesGrid.ColumnDefinitions.Count >= 3 && ChangesGrid.ColumnDefinitions[0].ActualWidth > 150)
        {
            changesListWidth = ChangesGrid.ColumnDefinitions[0].ActualWidth;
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
                GraphWidth = new GridLength(Math.Max(60, columns[0].ActualWidth)),
                AuthorWidth = new GridLength(Math.Max(40, columns[4].ActualWidth)),
                DateWidth = new GridLength(Math.Max(40, columns[6].ActualWidth)),
                CommitWidth = new GridLength(Math.Max(40, columns[8].ActualWidth)),
            });
        }

        if (SidebarBorder.IsVisible && SidebarBorder.Bounds.Height > 0)
        {
            viewModel.SidebarScrollOffset = Math.Max(0, SidebarScrollViewer.Offset.Y);
        }

        var maximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            _normalPosition = Position;
            _normalSize = ClientSize;
        }

        var normalWidth = _normalSize.Width > 200 ? _normalSize.Width : Width;
        var normalHeight = _normalSize.Height > 150 ? _normalSize.Height : Height;
        viewModel.SaveWindowPlacement(_normalPosition.X, _normalPosition.Y, normalWidth, normalHeight, maximized);
        viewModel.SaveLayoutSizes(sidebarWidth, historyHeight, filesWidth, rightDetailsWidth, rightFilesHeight, offFilesWidth, changesListWidth);
    }
}
