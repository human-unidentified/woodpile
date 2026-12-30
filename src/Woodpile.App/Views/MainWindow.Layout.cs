using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private bool _historySplitterDragging;
    private bool _commitHeaderDragged;
    private double _commitFileRowHeight = MinClickTargetHeight;

    private void ApplyChangesLayout(MainWindowViewModel? viewModel)
    {
        if (viewModel is not null && ChangesGrid.ColumnDefinitions.Count >= 3)
        {
            ChangesGrid.ColumnDefinitions[0].Width = new GridLength(
                Math.Max(LayoutLimits.ChangesListMinWidth, viewModel.ChangesListWidth));
        }
    }

    private void UpdateCommitHeaderHeight()
    {
        var subjectLine = GetCommitLineHeight("UiFont14");
        var bodyLine = GetCommitLineHeight("UiFont12");
        var rowHeight = GetCommitRowHeight();

        CommitSubjectText.LineHeight = subjectLine;
        CommitSubjectText.Height = subjectLine * 2;
        CommitBodyText.LineHeight = bodyLine;
        CommitAuthorRow.Height = rowHeight;
        CommitParentsRow.Height = rowHeight;
        CommitActionsRow.Height = rowHeight;

        // The height depends on the panel size and the saved height, never on the commit.
        var saved = (DataContext as MainWindowViewModel)?.CommitHeaderHeight ?? 0;
        if (saved > 0 && GetCommitHeaderLimits() is var (min, max) && min <= max)
        {
            CommitHeaderBorder.Height = Math.Clamp(saved, min, max);
            return;
        }

        var panel = DetailsBorder.Bounds.Height - DetailsBorder.BorderThickness.Top;
        var room = _currentLayout == LayoutMode.Right
            ? panel - LayoutLimits.DiffMinHeight - LayoutLimits.SplitterSize
            : panel;
        var height = GetCommitHeaderHeight(GetCommitDetailsForm(room).BodyLines);
        CommitHeaderBorder.Height = _currentLayout == LayoutMode.Bottom
            ? Math.Max(height, Math.Floor(DetailsBorder.Bounds.Height * BottomCommitHeaderHeightRatio))
            : height;
    }

    // From one message line to the Files label with two file rows below it.
    private (double Min, double Max) GetCommitHeaderLimits()
    {
        var rowHeight = CommitFilesList.GetRealizedContainers()
            .Where(container => container.IsVisible)
            .Select(container => container.Bounds.Height)
            .DefaultIfEmpty(0)
            .Max();
        // A commit with no files has no row to measure.
        if (rowHeight > 0)
        {
            _commitFileRowHeight = rowHeight;
        }

        var border = FilesBorder.BorderThickness;
        var max = FilesBorder.Bounds.Height - border.Top - border.Bottom - LayoutLimits.SplitterSize
            - CommitFilesHeader.Bounds.Height - (2 * _commitFileRowHeight);
        return (GetCommitHeaderHeight(1), Math.Floor(max));
    }

    private void OnCommitHeaderSplitterDragDelta(object? sender, VectorEventArgs e)
    {
        if (e.Vector.Y != 0 && DataContext is MainWindowViewModel viewModel
            && GetCommitHeaderLimits() is var (min, max) && min <= max)
        {
            viewModel.CommitHeaderHeight = Math.Clamp(CommitHeaderBorder.Bounds.Height + e.Vector.Y, min, max);
            _commitHeaderDragged = true;
            UpdateCommitHeaderHeight();
        }
    }

    private void OnCommitHeaderSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        if (_commitHeaderDragged && DataContext is MainWindowViewModel viewModel)
        {
            _commitHeaderDragged = false;
            viewModel.SaveCommitHeaderHeight(viewModel.CommitHeaderHeight);
        }
    }

    private void OnCommitHeaderSplitterDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.SaveCommitHeaderHeight(0);
            UpdateCommitHeaderHeight();
        }
    }

    private (int BodyLines, int FileRows) GetCommitDetailsForm(double room)
    {
        var forms = _currentLayout == LayoutMode.Bottom ? BottomDetailsForms : FixedDetailsForms;
        foreach (var form in forms)
        {
            if (GetCommitDetailsHeight(form) <= room)
            {
                return form;
            }
        }

        return forms[^1];
    }

    // The commit header, the Files label and the file rows.
    private double GetCommitDetailsHeight((int BodyLines, int FileRows) form) =>
        GetCommitHeaderHeight(form.BodyLines)
        + FilesLabelMargin + GetCommitLineHeight("UiFont11")
        + (form.FileRows * GetCommitLineHeight("UiFont12"));

    private double GetCommitHeaderHeight(int bodyLines)
    {
        var padding = CommitHeaderBorder.Padding;
        var border = CommitHeaderBorder.BorderThickness;
        return padding.Top + padding.Bottom + border.Top + border.Bottom
            + (2 * GetCommitLineHeight("UiFont14"))
            + (3 * GetCommitRowHeight())
            + (4 * UiTokens.Space(2))
            + (bodyLines * GetCommitLineHeight("UiFont12"));
    }

    private double GetCommitRowHeight() =>
        Math.Max(MinClickTargetHeight, Math.Ceiling(UiTokens.Size("UiFont12") * 4 / 3) + 8);

    private double GetCommitLineHeight(string fontKey) => Math.Ceiling(UiTokens.Size(fontKey) * 1.35);

    // Reserve room for one full row: the chrome above the list (pane bar and
    // column header) plus one row height. Both change with the UI font size, so measure them
    // instead of using a fixed pixel minimum. Before the first layout pass nothing is measured
    // and the fixed floor applies until the layout clamp runs.
    private double GetHistoryMinHeight()
    {
        var chrome = HistoryGrid.RowDefinitions.Count >= 2
            ? HistoryGrid.RowDefinitions[0].ActualHeight + HistoryGrid.RowDefinitions[1].ActualHeight
            : 0;
        var rowHeight = UiTokens.Size("HistoryRowHeight");
        // A realized row can be taller than the token row (branch badges). The first realized
        // row may be a buffer row, so use the tallest realized height.
        var realizedHeight = HistoryList.GetRealizedContainers()
            .Select(container => container.Bounds.Height)
            .DefaultIfEmpty(0)
            .Max();
        if (realizedHeight > rowHeight)
        {
            rowHeight = realizedHeight;
        }

        return Math.Max(
            LayoutLimits.HistoryMinHeight,
            LayoutLimits.HistoryMinHeightFor(chrome, rowHeight));
    }

    private static void CapturePinnedSidebarWidth(MainWindowViewModel viewModel, Border sidebarBorder)
    {
        if (viewModel.SidebarMode == SidebarMode.Pinned && sidebarBorder.IsVisible && sidebarBorder.Bounds.Width > 0)
        {
            viewModel.SidebarWidth = Math.Max(LayoutLimits.SidebarMinWidth, sidebarBorder.Bounds.Width);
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
        var historyPlace = FirstVisibleHistoryRow();
        if (_layoutApplied)
        {
            SaveSessionState();
        }

        _currentLayout = layout;
        ApplyHistoryHeaderMode(layout);
        HistoryList.ItemTemplate = layout == LayoutMode.Right ? _historyCompactRowTemplate : _historyRowTemplate;

        var sizes = DataContext as MainWindowViewModel;

        if (layout == LayoutMode.Bottom)
        {
            _offDetailsOpen = false;
            MainContentGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition
                {
                    Height = new GridLength(1, GridUnitType.Star),
                    MinHeight = GetHistoryMinHeight(),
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
            DetailsBorder.ZIndex = 0;
            DetailsBorder.Classes.Set("lineTop", true);
            ConfigureDetails(horizontalSplit: false);
        }
        else if (layout == LayoutMode.Right)
        {
            _offDetailsOpen = false;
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
            DetailsBorder.ZIndex = 0;
            DetailsBorder.Classes.Set("lineTop", false);
            ConfigureDetails(horizontalSplit: true);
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
            DetailsBorder.ZIndex = 1;
            DetailsBorder.IsVisible = _offDetailsOpen;
            DetailsBorder.Classes.Set("lineTop", false);
            ConfigureDetails(horizontalSplit: false);
        }

        var mainRows = Math.Max(MainContentGrid.RowDefinitions.Count, 1);
        var mainColumns = Math.Max(MainContentGrid.ColumnDefinitions.Count, 1);
        Grid.SetRowSpan(ChangesOverlay, mainRows);
        Grid.SetColumnSpan(ChangesOverlay, mainColumns);
        Grid.SetRowSpan(FileHistoryOverlay, mainRows);
        Grid.SetColumnSpan(FileHistoryOverlay, mainColumns);
        Grid.SetRowSpan(BlameOverlay, mainRows);
        Grid.SetColumnSpan(BlameOverlay, mainColumns);

        OffDetailsBackButton.IsVisible = layout == LayoutMode.Off && _offDetailsOpen;
        ApplyChangesLayout(sizes);
        UpdateCommitHeaderHeight();
        _layoutApplied = true;
        UpdateResponsiveSidebar();
        // No constraint enforcement here: the bounds still show the old layout until the next layout
        // pass, so a clamp would use the old panel size. The LayoutUpdated handlers enforce the
        // constraints after that pass, with the new bounds.
        if (historyPlace is not null)
        {
            RestoreHistoryPlace(historyPlace);
        }
    }

    private void OnOffDetailsBackClick(object? sender, RoutedEventArgs e)
    {
        _offDetailsOpen = false;
        ApplyLayout(_currentLayout);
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
            && MainContentGrid.RowDefinitions[0].ActualHeight <= GetHistoryMinHeight() + 0.5)
        {
            AlignHistoryAtMinimum();
        }

        SaveSessionState();
    }

    private void AlignHistoryAtMinimum()
    {
        if (FirstVisibleHistoryRow() is { Y: < -0.5 } place)
        {
            RestoreHistoryPlace(place with { Y = 0 });
        }
    }

    private void ConfigureDetails(bool horizontalSplit)
    {
        var sizes = DataContext as MainWindowViewModel;
        if (horizontalSplit)
        {
            DetailsInnerGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition
                {
                    Height = new GridLength(Math.Max(LayoutLimits.RightFilesMinHeight, sizes?.RightFilesHeight ?? Settings.LayoutSettings.DefaultRightFilesHeight)),
                    MinHeight = LayoutLimits.RightFilesMinHeight,
                },
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition
                {
                    Height = new GridLength(1, GridUnitType.Star),
                    MinHeight = LayoutLimits.DiffMinHeight,
                },
            };
            DetailsInnerGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            };
            Grid.SetRow(FilesBorder, 0);
            Grid.SetColumn(FilesBorder, 0);
            FilesBorder.Classes.Set("lineBottom", true);
            FilesBorder.Classes.Set("lineRight", false);
            Grid.SetRow(FilesDiffSplitter, 1);
            Grid.SetColumn(FilesDiffSplitter, 0);
            FilesDiffSplitter.ResizeDirection = GridResizeDirection.Rows;
            FilesDiffSplitter.Width = double.NaN;
            FilesDiffSplitter.Height = LayoutLimits.SplitterSize;
            Grid.SetRow(DiffGrid, 2);
            Grid.SetColumn(DiffGrid, 0);
        }
        else
        {
            var filesWidth = Math.Max(
                LayoutLimits.FilesMinWidth,
                (_currentLayout == LayoutMode.Off ? sizes?.OffFilesWidth : sizes?.FilesWidth) ?? Settings.LayoutSettings.DefaultFilesWidth);
            DetailsInnerGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
            };
            DetailsInnerGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition
                {
                    Width = new GridLength(filesWidth),
                    MinWidth = LayoutLimits.FilesMinWidth,
                },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = LayoutLimits.DiffMinWidth,
                },
            };
            Grid.SetRow(FilesBorder, 0);
            Grid.SetColumn(FilesBorder, 0);
            FilesBorder.Classes.Set("lineRight", true);
            FilesBorder.Classes.Set("lineBottom", false);
            Grid.SetRow(FilesDiffSplitter, 0);
            Grid.SetColumn(FilesDiffSplitter, 1);
            FilesDiffSplitter.ResizeDirection = GridResizeDirection.Columns;
            FilesDiffSplitter.Width = LayoutLimits.SplitterSize;
            FilesDiffSplitter.Height = double.NaN;
            Grid.SetRow(DiffGrid, 0);
            Grid.SetColumn(DiffGrid, 2);
        }

        FilesDiffSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
        FilesDiffSplitter.VerticalAlignment = VerticalAlignment.Stretch;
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
            ClampDetails();
            ClampChanges();
            ClampFileHistory();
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

            var historyMinHeight = GetHistoryMinHeight();
            rows[0].MinHeight = historyMinHeight;
            rows[2].MaxHeight = double.PositiveInfinity;
            if (available <= 0)
            {
                return;
            }

            var room = available - historyMinHeight - splitter;
            var border = DetailsBorder.BorderThickness.Top;
            var needed = GetCommitDetailsHeight(GetCommitDetailsForm(room - border)) + border;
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

    private void ClampDetails()
    {
        var rows = DetailsInnerGrid.RowDefinitions;
        var columns = DetailsInnerGrid.ColumnDefinitions;
        if (rows.Count >= 3 && columns.Count == 1)
        {
            rows[2].MinHeight = LayoutLimits.DiffMinHeight;
            var available = DetailsInnerGrid.Bounds.Height;
            if (available <= 0)
            {
                return;
            }

            var splitter = rows[1].ActualHeight > 0 ? rows[1].ActualHeight : LayoutLimits.SplitterSize;
            var room = available - LayoutLimits.DiffMinHeight - splitter;
            var filesMinHeight = LayoutLimits.RightFilesMinHeight;
            if (_currentLayout == LayoutMode.Right)
            {
                var needed = GetCommitDetailsHeight(GetCommitDetailsForm(room));
                filesMinHeight = Math.Min(needed, Math.Max(LayoutLimits.RightFilesMinHeight, room));
            }

            rows[0].MinHeight = filesMinHeight;
            var maxFiles = Math.Max(filesMinHeight, room);
            if (rows[0].Height.IsAbsolute && rows[0].Height.Value > maxFiles + 0.5)
            {
                rows[0].Height = new GridLength(maxFiles);
            }

            return;
        }

        if (columns.Count >= 3 && rows.Count == 1)
        {
            columns[0].MinWidth = LayoutLimits.FilesMinWidth;
            columns[2].MinWidth = LayoutLimits.DiffMinWidth;
            if (!columns[0].Width.IsAbsolute)
            {
                return;
            }

            var available = DetailsInnerGrid.Bounds.Width;
            if (available <= 0)
            {
                return;
            }

            var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : LayoutLimits.SplitterSize;
            var maxFiles = Math.Max(
                LayoutLimits.FilesMinWidth,
                available - LayoutLimits.DiffMinWidth - splitter);
            var current = columns[0].Width.Value;
            var clamped = Math.Clamp(current, LayoutLimits.FilesMinWidth, maxFiles);
            if (Math.Abs(current - clamped) > 0.5)
            {
                columns[0].Width = new GridLength(clamped);
            }
        }
    }

    private void ClampChanges()
    {
        if (ChangesGrid.ColumnDefinitions.Count < 3)
        {
            return;
        }

        var columns = ChangesGrid.ColumnDefinitions;
        columns[0].MinWidth = LayoutLimits.ChangesListMinWidth;
        columns[2].MinWidth = LayoutLimits.ChangesDiffMinWidth;
        if (!columns[0].Width.IsAbsolute)
        {
            return;
        }

        var available = ChangesGrid.Bounds.Width;
        if (available <= 0)
        {
            return;
        }

        var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : LayoutLimits.SplitterSize;
        var maxList = Math.Max(
            LayoutLimits.ChangesListMinWidth,
            available - LayoutLimits.ChangesDiffMinWidth - splitter);
        var current = columns[0].Width.Value;
        var clamped = Math.Clamp(current, LayoutLimits.ChangesListMinWidth, maxList);
        if (Math.Abs(current - clamped) > 0.5)
        {
            columns[0].Width = new GridLength(clamped);
        }
    }

    private void ClampFileHistory()
    {
        if (FileHistoryGrid.ColumnDefinitions.Count < 3)
        {
            return;
        }

        var columns = FileHistoryGrid.ColumnDefinitions;
        columns[0].MinWidth = LayoutLimits.FileHistoryListMinWidth;
        columns[2].MinWidth = LayoutLimits.FileHistoryDiffMinWidth;
        if (!columns[0].Width.IsAbsolute)
        {
            return;
        }

        var available = FileHistoryGrid.Bounds.Width;
        if (available <= 0)
        {
            return;
        }

        var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : LayoutLimits.SplitterSize;
        var maxList = Math.Max(
            LayoutLimits.FileHistoryListMinWidth,
            available - LayoutLimits.FileHistoryDiffMinWidth - splitter);
        var current = columns[0].Width.Value;
        var clamped = Math.Clamp(current, LayoutLimits.FileHistoryListMinWidth, maxList);
        if (Math.Abs(current - clamped) > 0.5)
        {
            columns[0].Width = new GridLength(clamped);
        }
    }
}
