using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The history toolbar, the column header and the commit list.</summary>
public sealed partial class HistoryPane : Grid
{
    private const double HistoryDescriptionMinWidth = 96;
    private const double HistoryCellHorizontalPadding = 16;
    private const double HistoryGraphMinWidth = 60;
    private const double HistoryGraphMaxWidth = 272;
    private const double HistoryAuthorMinWidth = 60;
    private const double HistoryDateMinWidth = 48;
    private const double HistoryCommitMinWidth = 60;

    private LayoutMode _layout = LayoutMode.Bottom;
    private bool _syncingHistorySelection;
    private bool _historyGraphDragMoved;
    private readonly ReusedRowTemplate _historyRowTemplate;
    private readonly ReusedRowTemplate _historyCompactRowTemplate;

    public HistoryPane()
    {
        InitializeComponent();
        _historyRowTemplate = new(HistoryList, (IDataTemplate)Resources["HistoryRowSingleTemplate"]!);
        _historyCompactRowTemplate = new(HistoryList, (IDataTemplate)Resources["HistoryRowCompactTemplate"]!);
        HistoryList.AddHandler(InputElement.KeyDownEvent, OnHistoryKeyDown, RoutingStrategies.Tunnel);
    }

    internal MainWindow Owner { get; set; } = null!;

    internal void ApplyLayout(LayoutMode layout)
    {
        _layout = layout;
        ApplyHistoryHeaderMode(layout);
        HistoryList.ItemTemplate = layout == LayoutMode.Right ? _historyCompactRowTemplate : _historyRowTemplate;
    }

    // Reserve room for one full row: the chrome above the list (pane bar and
    // column header) plus one row height. Both change with the UI font size, so measure them
    // instead of using a fixed pixel minimum. Before the first layout pass nothing is measured
    // and the fixed floor applies until the layout clamp runs.
    internal double GetHistoryMinHeight()
    {
        var chrome = RowDefinitions.Count >= 2
            ? RowDefinitions[0].ActualHeight + RowDefinitions[1].ActualHeight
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

    private void OnShowChangesClick(object? sender, RoutedEventArgs e) => Owner.OnShowChangesClick(sender, e);

    private void OnShowHistoryClick(object? sender, RoutedEventArgs e) => Owner.OnShowHistoryClick(sender, e);

    private void OnHistoryContextRequested(object? sender, ContextRequestedEventArgs e) => Owner.OnHistoryContextRequested(sender, e);

    private bool _historyHadFocus;

    /// <summary>Null at the top of the list: there a new commit must show.</summary>
    internal HistoryPlace? FirstVisibleHistoryRow()
    {
        if (HistoryList.Scroll is not { Offset.Y: > 0 })
        {
            return null;
        }

        HistoryPlace? first = null;
        foreach (var container in HistoryList.GetRealizedContainers())
        {
            if (container is { IsVisible: true, DataContext: HistoryRow row }
                && container.TranslatePoint(default, HistoryList) is { } point
                && point.Y > -container.Bounds.Height
                && (first is null || point.Y < first.Value.Y))
            {
                first = new HistoryPlace(row.Sha, point.Y);
            }
        }

        return first;
    }

    internal int IndexOfShownCommit(string sha) => HistoryList.ItemsSource switch
    {
        HistoryItemsSource rows => rows.IndexOfSha(sha),
        SearchResultsSource results => results.IndexOfSha(sha),
        _ => -1,
    };

    internal void RestoreHistoryPlace(HistoryPlace? place)
    {
        if (HistoryList.Scroll is not { } scroll)
        {
            return;
        }

        if (place is not { } anchor)
        {
            scroll.Offset = new Vector(scroll.Offset.X, 0);
            HistoryList.UpdateLayout();
            return;
        }

        if (IndexOfShownCommit(anchor.Sha) is var index and >= 0)
        {
            PlaceHistoryRow(scroll, index, anchor.Y);
        }
    }

    /// <summary>A row out of view goes to the middle, so the user sees what is around it.</summary>
    private void RevealHistoryRow(int index)
    {
        HistoryList.UpdateLayout();
        if (HistoryList.Scroll is not { } scroll
            || HistoryList.GetRealizedContainers().FirstOrDefault()?.Bounds.Height is not { } rowHeight)
        {
            HistoryList.ScrollIntoView(index);
            return;
        }

        // All rows have the same height.
        var top = HistoryList.ContainerFromIndex(index)?.TranslatePoint(default, HistoryList)?.Y
            ?? (index * rowHeight) - scroll.Offset.Y;
        var offset = HistoryReveal.OffsetToShow(scroll.Offset.Y, top, rowHeight, scroll.Viewport.Height, scroll.Extent.Height);
        if (offset != scroll.Offset.Y)
        {
            PlaceHistoryRow(scroll, index, top + scroll.Offset.Y - offset);
        }
    }

    private void PlaceHistoryRow(IScrollable scroll, int index, double top)
    {
        HistoryList.ScrollIntoView(index);
        // The scroll viewer can still follow a row of the old list and move the offset in the next pass.
        for (var pass = 0; pass < 3; pass++)
        {
            HistoryList.ItemsPanelRoot?.InvalidateMeasure();
            HistoryList.UpdateLayout();
            if (HistoryList.ContainerFromIndex(index)?.TranslatePoint(default, HistoryList) is not { } point)
            {
                HistoryList.ScrollIntoView(index);
            }
            else if (Math.Abs(point.Y - top) > 0.5)
            {
                scroll.Offset = new Vector(scroll.Offset.X, scroll.Offset.Y + point.Y - top);
            }
        }

        HistoryList.UpdateLayout();
    }

    internal void OnHistoryRowsReplacing()
    {
        _historyHadFocus = Owner.IsFocusInside(HistoryList);
        _syncingHistorySelection = true;
    }

    internal void OnHistoryRowsReplaced(bool revealSelected, HistoryPlace? place)
    {
        try
        {
            if (Owner.SyncedTab is not { } tab || HistoryList.ItemsSource is not IList)
            {
                return;
            }

            var selected = tab.CommitDetails.SelectedCommit is { } commit ? IndexOfShownCommit(commit.Sha) : -1;
            HistoryList.SelectedIndex = selected;
            HistoryList.UpdateLayout();
            RestoreHistoryPlace(place);
            var isPlaceLost = place is { } old && IndexOfShownCommit(old.Sha) < 0;
            if ((revealSelected || isPlaceLost) && selected >= 0)
            {
                RevealHistoryRow(selected);
            }

            if (_historyHadFocus && selected >= 0)
            {
                (HistoryList.ContainerFromIndex(selected) ?? HistoryList).Focus(NavigationMethod.Pointer);
            }
        }
        finally
        {
            _syncingHistorySelection = false;
        }
    }

    internal void OnHistorySelectionRestored()
    {
        if (Owner.SyncedTab?.CommitDetails.SelectedCommit is not { } commit
            || HistoryList.ItemsSource is not IList
            || HistoryList.Selection.SelectedIndexes.Count > 0)
        {
            return;
        }

        _syncingHistorySelection = true;
        try
        {
            HistoryList.SelectedIndex = IndexOfShownCommit(commit.Sha);
        }
        finally
        {
            _syncingHistorySelection = false;
        }
    }

    // A "replace" event of the collection would clear the selection and the focus, so the visible rows get their new data here.
    internal void OnHistoryLabelsUpdated()
    {
        if (HistoryList.ItemsSource is not IList rows)
        {
            return;
        }

        // The panel keeps the focused row when it is out of view, and GetRealizedContainers() does not return that row.
        foreach (var container in HistoryList.ItemsPanelRoot?.Children ?? [])
        {
            if (container is ListBoxItem { DataContext: HistoryRow } item
                && HistoryList.IndexFromContainer(item) is var index and >= 0
                && index < rows.Count)
            {
                var row = rows[index];
                item.SetCurrentValue(DataContextProperty, row);
                item.SetCurrentValue(ContentControl.ContentProperty, row);
            }
        }
    }

    internal void SyncHistorySelectionFromViewModel()
    {
        if (_syncingHistorySelection
            || Owner.SyncedTab is not { } tab
            || DataContext is not MainWindowViewModel viewModel
            || !ReferenceEquals(viewModel.ActiveTab, tab)
            || tab.CommitDetails.IsComparingCommits)
        {
            return;
        }

        _syncingHistorySelection = true;
        try
        {
            var selectedItems = HistoryList.SelectedItems;
            if (selectedItems is null)
            {
                return;
            }

            var row = tab.CommitDetails.SelectedCommit;
            if (row is null)
            {
                if (selectedItems.Count > 0)
                {
                    selectedItems.Clear();
                }

                return;
            }

            // The list creates a new row object on every read, so rows are compared by commit.
            if (selectedItems.Count == 1 && selectedItems[0] is HistoryRow shown && shown.Sha == row.Sha)
            {
                return;
            }

            selectedItems.Clear();
            if (HistoryList.ItemsSource is IList rows && rows.Contains(row))
            {
                selectedItems.Add(row);
                if (!tab.CommitDetails.IsRestoringSelection)
                {
                    RevealHistoryRow(rows.IndexOf(row));
                }
            }
        }
        finally
        {
            _syncingHistorySelection = false;
        }
    }

    private async void OnSearchViaGitClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await tab.SearchFilesViaGitAsync();
            }
        }, "Search files");
    }

    private HistoryFilterPanel? _historyFilterPanel;

    private void OnHistoryFilterOpened(object? sender, EventArgs e)
    {
        if (sender is Flyout { Content: HistoryFilterPanel panel })
        {
            if (!ReferenceEquals(_historyFilterPanel, panel))
            {
                if (_historyFilterPanel is not null)
                {
                    _historyFilterPanel.ClearFilterRequested -= OnHistoryFilterClearRequested;
                }

                _historyFilterPanel = panel;
                panel.ClearFilterRequested += OnHistoryFilterClearRequested;
            }

            panel.FocusInitial();
        }
    }

    private async void OnClearHistoryFilterClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(
            () =>
            {
                if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
                {
                    tab.ClearHistoryFilter();
                }

                return Task.CompletedTask;
            },
            "Clear history filter");
    }

    private void OnHistoryFilterClearRequested(object? sender, EventArgs e) =>
        OnClearHistoryFilterClick(sender, new RoutedEventArgs());

    private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && sender is TextBox box)
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                tab.SearchText = string.Empty;
            }

            box.Text = string.Empty;
            e.Handled = true;
        }
    }

    private async void OnHistorySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (_syncingHistorySelection
                || sender is not ListBox list
                || DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                // A tab switch clears the selection of the list before the window moves to the new tab.
                || !ReferenceEquals(tab, Owner.SyncedTab))
            {
                return;
            }

            var rows = list.ItemsSource as IList;
            var selection = HistorySelection.Resolve(
                rows is null ? [] : list.Selection.SelectedIndexes,
                () => rows!.IndexOf(tab.CommitDetails.SelectedCommit));
            var shown = RowAt(selection.Shown);
            if (shown is not null && RowAt(selection.Older) is { } older)
            {
                await tab.CommitDetails.ShowCommitComparisonAsync(older, shown);
                return;
            }

            await tab.CommitDetails.ShowSingleCommitAsync(shown);

            HistoryRow? RowAt(int? index) => index is { } i && i < rows!.Count ? rows[i] as HistoryRow : null;
        }, "Commit details");
    }

    private void OnHistoryListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.None
            && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is HistoryRow row
            && DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
        {
            e.Handled = true;
            Owner.CommitWindows(viewModel).Open(tab, row);
        }
    }

    private async void OnHistoryKeyDown(object? sender, KeyEventArgs e)
    {
        var opensWindow = e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && HistoryList.Selection.Count == 1;
        if (!(opensWindow || MainWindow.IsContextMenuKey(e))
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        if (focused is TextBox)
        {
            return;
        }

        var commit = focused is null ? null : MainWindow.FindContextItem<HistoryRow>(focused, null);
        commit ??= tab.CommitDetails.SelectedCommit;
        if (commit is null)
        {
            return;
        }

        e.Handled = true;
        if (opensWindow)
        {
            Owner.CommitWindows(viewModel).Open(tab, commit);
            return;
        }

        await Owner.RunUiAsync(
            () => Owner.ShowHistoryContextMenuAsync(focused ?? HistoryList, commit, viewModel, tab, showAtPointer: false),
            "Commit actions");
    }

    private async void OnShowCurrentBranchClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (sender is ToggleButton toggle)
            {
                toggle.IsChecked = true;
            }

            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await tab.SetHistoryScopeAsync(false);
            }
        }, "History scope");
    }

    private async void OnShowAllBranchesClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (sender is ToggleButton toggle)
            {
                toggle.IsChecked = true;
            }

            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await tab.SetHistoryScopeAsync(true);
            }
        }, "History scope");
    }
}
