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
    private void SyncHistorySelectionFromViewModel()
    {
        if (_syncingHistorySelection
            || _historySelectionTab is not { } tab
            || DataContext is not MainWindowViewModel viewModel
            || !ReferenceEquals(viewModel.ActiveTab, tab)
            || tab.IsComparingCommits)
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

            var row = tab.SelectedCommit;
            if (row is null)
            {
                if (selectedItems.Count > 0)
                {
                    selectedItems.Clear();
                }

                return;
            }

            if (selectedItems.Count == 1 && ReferenceEquals(selectedItems[0], row))
            {
                return;
            }

            selectedItems.Clear();
            if (HistoryList.Items.OfType<HistoryRow>().Contains(row))
            {
                selectedItems.Add(row);
                HistoryList.ScrollIntoView(row);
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
                || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var selected = new List<HistoryRow>();
            if (list.SelectedItems is not null)
            {
                foreach (var item in list.Items)
                {
                    if (item is HistoryRow row && list.SelectedItems.Contains(row))
                    {
                        selected.Add(row);
                    }
                }
            }

            if (selected.Count == 2)
            {
                await tab.ShowCommitComparisonAsync(selected[1], selected[0]);
                return;
            }

            HistoryRow? target = selected.Count switch
            {
                0 => null,
                1 => selected[0],
                _ => tab.SelectedCommit is { } current && selected.Contains(current) ? current : selected[0],
            };
            await tab.ShowSingleCommitAsync(target);
        }, "Commit details");
    }

    private void OnHistoryListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_currentLayout == "Off"
            && DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab?.SelectedCommit is not null)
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
        commit ??= tab.SelectedCommit;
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

    private void OnDiffModeInlineClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.SetDiffMode(DiffViewMode.Inline);
        }
    }

    private void OnDiffModeSideBySideClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.SetDiffMode(DiffViewMode.SideBySide);
        }
    }

    private void OnCloseFileHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            tab.CloseFileHistory();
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

            await tab.ShowFileHistorySelectionAsync(selected);
        }, "File history");
    }

    private void OnFindInHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.IsChangesView = false;
            tab.CloseFileHistory();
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
            var sha = (DataContext as MainWindowViewModel)?.ActiveTab?.SelectedCommit?.Sha;
            if (string.IsNullOrEmpty(sha))
            {
                return;
            }

            await CopyTextAsync(sha);
        }, "Copy commit SHA");
    }
}
