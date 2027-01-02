using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private bool _historySplitterDragging;

    private void ApplyChangesLayout(MainWindowViewModel? viewModel)
    {
        if (viewModel is not null)
        {
            ChangesOverlay.ApplyListWidth(viewModel.ChangesListWidth);
        }
    }

    private void OnMenuLayoutClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string layout } && DataContext is MainWindowViewModel viewModel)
        {
            SwitchLayout(viewModel, LayoutModeText.Parse(layout));
        }
    }

    private void SwitchLayout(MainWindowViewModel viewModel, LayoutMode layout)
    {
        viewModel.SetLayout(layout);
        ApplyLayout(viewModel.Layout);
    }

    private void ApplyLayout(LayoutMode layout)
    {
        var historyPlace = HistoryGrid.FirstVisibleHistoryRow();
        if (_layoutApplied)
        {
            SaveSessionState();
        }

        _currentLayout = layout;
        HistoryGrid.ApplyLayout(layout);

        var sizes = DataContext as MainWindowViewModel;

        if (layout == LayoutMode.Bottom)
        {
            MainContentGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition
                {
                    Height = new GridLength(1, GridUnitType.Star),
                    MinHeight = HistoryGrid.GetHistoryMinHeight(),
                },
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition
                {
                    Height = new GridLength(Math.Max(LayoutLimits.DetailsMinHeight, sizes?.HistoryHeight ?? Settings.LayoutSettings.DefaultHistoryHeight)),
                    MinHeight = LayoutLimits.DetailsMinHeight,
                },
            };
            MainContentGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = LayoutLimits.HistoryMinWidth,
                },
            };
            Grid.SetRow(HistoryGrid, 0);
            Grid.SetColumn(HistoryGrid, 0);
            HistoryDetailsSplitter.IsVisible = true;
            Grid.SetRow(HistoryDetailsSplitter, 1);
            Grid.SetColumn(HistoryDetailsSplitter, 0);
            ConfigureMainSplitter(columns: false);
            Grid.SetRow(DetailsBorder, 2);
            Grid.SetColumn(DetailsBorder, 0);
            DetailsBorder.IsVisible = true;
            DetailsBorder.Classes.Set("lineTop", true);
            DetailsBorder.ConfigureDetails(layout);
        }
        else if (layout == LayoutMode.Right)
        {
            MainContentGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
            };
            MainContentGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = LayoutLimits.RightHistoryMinWidth,
                },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition
                {
                    Width = new GridLength(Math.Max(LayoutLimits.RightDetailsMinWidth, sizes?.RightDetailsWidth ?? Settings.LayoutSettings.DefaultRightDetailsWidth)),
                    MinWidth = LayoutLimits.RightDetailsMinWidth,
                },
            };
            Grid.SetRow(HistoryGrid, 0);
            Grid.SetColumn(HistoryGrid, 0);
            HistoryDetailsSplitter.IsVisible = true;
            Grid.SetRow(HistoryDetailsSplitter, 0);
            Grid.SetColumn(HistoryDetailsSplitter, 1);
            ConfigureMainSplitter(columns: true);
            Grid.SetRow(DetailsBorder, 0);
            Grid.SetColumn(DetailsBorder, 2);
            DetailsBorder.IsVisible = true;
            DetailsBorder.Classes.Set("lineTop", false);
            DetailsBorder.ConfigureDetails(layout);
        }
        else
        {
            MainContentGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
            };
            MainContentGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = LayoutLimits.HistoryMinWidth,
                },
            };
            Grid.SetRow(HistoryGrid, 0);
            Grid.SetColumn(HistoryGrid, 0);
            HistoryDetailsSplitter.IsVisible = false;
            Grid.SetRow(DetailsBorder, 0);
            Grid.SetColumn(DetailsBorder, 0);
            DetailsBorder.IsVisible = false;
            DetailsBorder.Classes.Set("lineTop", false);
            DetailsBorder.ConfigureDetails(layout);
        }

        var mainRows = Math.Max(MainContentGrid.RowDefinitions.Count, 1);
        var mainColumns = Math.Max(MainContentGrid.ColumnDefinitions.Count, 1);
        Grid.SetRowSpan(ChangesOverlay, mainRows);
        Grid.SetColumnSpan(ChangesOverlay, mainColumns);
        Grid.SetRowSpan(FileHistoryOverlay, mainRows);
        Grid.SetColumnSpan(FileHistoryOverlay, mainColumns);
        Grid.SetRowSpan(BlameOverlay, mainRows);
        Grid.SetColumnSpan(BlameOverlay, mainColumns);

        ApplyChangesLayout(sizes);
        DetailsBorder.UpdateCommitHeaderHeight();
        _layoutApplied = true;
        UpdateResponsiveSidebar();
        // No constraint enforcement here: the bounds still show the old layout until the next layout
        // pass, so a clamp would use the old panel size. The LayoutUpdated handlers enforce the
        // constraints after that pass, with the new bounds.
        if (historyPlace is not null)
        {
            HistoryGrid.RestoreHistoryPlace(historyPlace);
        }
    }

    private void ConfigureMainSplitter(bool columns)
    {
        HistoryDetailsSplitter.ResizeDirection = columns ? GridResizeDirection.Columns : GridResizeDirection.Rows;
        HistoryDetailsSplitter.Width = columns ? LayoutLimits.SplitterSize : double.NaN;
        HistoryDetailsSplitter.Height = columns ? double.NaN : LayoutLimits.SplitterSize;
        HistoryDetailsSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
        HistoryDetailsSplitter.VerticalAlignment = VerticalAlignment.Stretch;
    }

    private void OnHistoryDetailsSplitterDragStarted(object? sender, VectorEventArgs e) =>
        _historySplitterDragging = true;

    private void OnHistoryDetailsSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        _historySplitterDragging = false;
        if (_currentLayout == LayoutMode.Bottom && !ChangesOverlay.IsVisible
            && MainContentGrid.RowDefinitions.Count >= 3
            && MainContentGrid.RowDefinitions[0].ActualHeight <= HistoryGrid.GetHistoryMinHeight() + 0.5)
        {
            AlignHistoryAtMinimum();
        }

        SaveSessionState();
    }

    private void AlignHistoryAtMinimum()
    {
        if (HistoryGrid.FirstVisibleHistoryRow() is { Y: < -0.5 } place)
        {
            HistoryGrid.RestoreHistoryPlace(place with { Y = 0 });
        }
    }

    private double GetMainContentMinWidth() =>
        _currentLayout == LayoutMode.Right ? LayoutLimits.RightLayoutMinWidth : LayoutLimits.HistoryMinWidth;

    private void EnforceLayoutConstraints()
    {
        if (_enforcingConstraints || !_layoutApplied)
        {
            return;
        }

        _enforcingConstraints = true;
        try
        {
            ClampWorkspaceColumns();
            ClampMainContent();
            DetailsBorder.ClampDetails();
            ChangesOverlay.ClampColumns();
            FileHistoryOverlay.ClampColumns();
        }
        finally
        {
            _enforcingConstraints = false;
        }
    }

    private void ClampWorkspaceColumns()
    {
        var columns = WorkspaceGrid.ColumnDefinitions;
        if (columns.Count == 0)
        {
            return;
        }

        var mainMinWidth = GetMainContentMinWidth();
        if (columns.Count == 1)
        {
            columns[0].MinWidth = mainMinWidth;
            return;
        }

        if (columns.Count < 3)
        {
            return;
        }

        columns[2].MinWidth = mainMinWidth;
        if (_currentSidebarMode != SidebarMode.Pinned)
        {
            return;
        }

        columns[0].MinWidth = LayoutLimits.SidebarMinWidth;
        if (!columns[0].Width.IsAbsolute)
        {
            return;
        }

        var available = WorkspaceGrid.Bounds.Width;
        var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : LayoutLimits.SplitterSize;
        var maxSidebar = available > 0
            ? Math.Max(LayoutLimits.SidebarMinWidth, available - mainMinWidth - splitter)
            : double.PositiveInfinity;
        var current = columns[0].Width.Value;
        var clamped = Math.Clamp(current, LayoutLimits.SidebarMinWidth, maxSidebar);
        if (Math.Abs(current - clamped) > 0.5)
        {
            columns[0].Width = new GridLength(clamped);
        }
    }

    private void ClampMainContent()
    {
        if (_currentLayout == LayoutMode.Right && MainContentGrid.ColumnDefinitions.Count >= 3)
        {
            var columns = MainContentGrid.ColumnDefinitions;
            columns[0].MinWidth = LayoutLimits.RightHistoryMinWidth;
            columns[2].MinWidth = LayoutLimits.RightDetailsMinWidth;
            if (!columns[2].Width.IsAbsolute)
            {
                return;
            }

            var available = MainContentGrid.Bounds.Width;
            if (available <= 0)
            {
                return;
            }

            var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : LayoutLimits.SplitterSize;
            var maxRight = Math.Max(
                LayoutLimits.RightDetailsMinWidth,
                available - LayoutLimits.RightHistoryMinWidth - splitter);
            var current = columns[2].Width.Value;
            var clamped = Math.Clamp(current, LayoutLimits.RightDetailsMinWidth, maxRight);
            if (Math.Abs(current - clamped) > 0.5)
            {
                columns[2].Width = new GridLength(clamped);
            }
        }
        else if (_currentLayout == LayoutMode.Bottom && MainContentGrid.RowDefinitions.Count >= 3)
        {
            var rows = MainContentGrid.RowDefinitions;
            var available = MainContentGrid.Bounds.Height;
            var splitter = rows[1].ActualHeight > 0 ? rows[1].ActualHeight : LayoutLimits.SplitterSize;
            // Changes covers these rows. Rows higher than the window would push its Commit button out.
            // Only the limits change, so History gets its splitter height back.
            if (ChangesOverlay.IsVisible)
            {
                rows[0].MinHeight = 0;
                rows[2].MinHeight = 0;
                if (available > 0)
                {
                    rows[2].MaxHeight = Math.Max(0, available - splitter);
                }

                return;
            }

            var historyMinHeight = HistoryGrid.GetHistoryMinHeight();
            rows[0].MinHeight = historyMinHeight;
            rows[2].MaxHeight = double.PositiveInfinity;
            if (available <= 0)
            {
                return;
            }

            var room = available - historyMinHeight - splitter;
            var border = DetailsBorder.BorderThickness.Top;
            var needed = DetailsBorder.GetCommitDetailsHeight(DetailsBorder.GetCommitDetailsForm(room - border)) + border;
            var detailsMinHeight = Math.Min(needed, Math.Max(LayoutLimits.DetailsMinHeight, room));
            // At the minimum window size the details minimum does not fit next to one history
            // row. The history row wins; the details pane takes the room that is left. If even
            // that room is gone, the details height is capped at zero and the history shows as
            // many full rows as fit.
            rows[2].MinHeight = Math.Min(detailsMinHeight, Math.Max(0, room));

            // Only the upper bound: the details pane may grow until the history keeps its one
            // row. A preview of a large font raises the history minimum, so the room shrinks and
            // a raised height is cut back instead of kept after Cancel.
            var maxDetails = Math.Max(rows[2].MinHeight, Math.Max(0, room));
            if (rows[2].Height.IsAbsolute && rows[2].Height.Value > maxDetails + 0.5)
            {
                rows[2].Height = new GridLength(maxDetails);
                if (!_historySplitterDragging)
                {
                    AlignHistoryAtMinimum();
                }
            }
        }
    }
}
