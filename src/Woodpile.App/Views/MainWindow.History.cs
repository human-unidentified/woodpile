using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private bool _historyHadFocus;

    /// <summary>Null at the top of the list: there a new commit must show.</summary>
    private HistoryPlace? FirstVisibleHistoryRow()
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

    private int IndexOfShownCommit(string sha) => HistoryList.ItemsSource switch
    {
        HistoryItemsSource rows => rows.IndexOfSha(sha),
        SearchResultsSource results => results.IndexOfSha(sha),
        _ => -1,
    };

    private void RestoreHistoryPlace(HistoryPlace? place)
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

    private void OnHistoryRowsReplacing()
    {
        _historyHadFocus = IsFocusInside(HistoryList);
        _syncingHistorySelection = true;
    }

    private void OnHistoryRowsReplaced(bool revealSelected, HistoryPlace? place)
    {
        try
        {
            if (_historySelectionTab is not { } tab || HistoryList.ItemsSource is not IList)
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

    private void OnHistorySelectionRestored()
    {
        if (_historySelectionTab?.CommitDetails.SelectedCommit is not { } commit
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
    private void OnHistoryLabelsUpdated()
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

    private void SyncHistorySelectionFromViewModel()
    {
        if (_syncingHistorySelection
            || _historySelectionTab is not { } tab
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
        await RunUiAsync(async () =>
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
        await RunUiAsync(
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
        await RunUiAsync(async () =>
        {
            if (_syncingHistorySelection
                || sender is not ListBox list
                || DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                // A tab switch clears the selection of the list before the window moves to the new tab.
                || !ReferenceEquals(tab, _historySelectionTab))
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
        if (_currentLayout == LayoutMode.Off
            && DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab?.CommitDetails.SelectedCommit is not null)
        {
            _offDetailsOpen = true;
            ApplyLayout(_currentLayout);
        }
    }

    private async void OnHistoryKeyDown(object? sender, KeyEventArgs e)
    {
        if (!IsContextMenuKey(e)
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

        var commit = focused is null ? null : FindContextItem<HistoryRow>(focused, null);
        commit ??= tab.CommitDetails.SelectedCommit;
        if (commit is null)
        {
            return;
        }

        e.Handled = true;
        await RunUiAsync(
            () => ShowHistoryContextMenuAsync(focused ?? HistoryList, commit, viewModel, tab, showAtPointer: false),
            "Commit actions");
    }

    private async void OnShowCurrentBranchClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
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
        await RunUiAsync(async () =>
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

    private void OnCloseFileHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            tab.FileHistory.Close();
        }
    }

    private async void OnOpenFileHistoryInBrowserClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            await RunUiAsync(() => BrowserFlow.OpenFileHistoryFromOverlayAsync(tab), "Open in browser");
        }
    }

    private async void OnFileHistorySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not ListBox list || DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var selected = new List<FileHistoryEntry>();
            if (list.SelectedItems is not null)
            {
                foreach (var item in list.SelectedItems)
                {
                    if (item is FileHistoryEntry entry)
                    {
                        selected.Add(entry);
                    }
                }
            }

            await tab.FileHistory.ShowSelectionAsync(selected);
        }, "File history");
    }

    private void OnFindInHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.IsChangesView = false;
            tab.FileHistory.Close();
        }

        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private async void OnParentClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab }
                && sender is Button { DataContext: SidebarRefItem item }
                && !string.IsNullOrEmpty(item.Sha))
            {
                await tab.SelectCommitByShaAsync(item.Sha);
            }
        }, "Open commit");
    }

    private async void OnCopyShaClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            var sha = (DataContext as MainWindowViewModel)?.ActiveTab?.CommitDetails.SelectedCommit?.Sha;
            if (string.IsNullOrEmpty(sha))
            {
                return;
            }

            await CopyTextAsync(sha);
        }, "Copy commit SHA");
    }
}
