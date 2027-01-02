using Avalonia.Controls;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The history of one file. It covers the history and the details of the window.</summary>
public sealed partial class FileHistoryView : Grid
{
    public FileHistoryView() => InitializeComponent();

    internal MainWindow Owner { get; set; } = null!;

    internal void ClampColumns()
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

    private void OnBlameClick(object? sender, RoutedEventArgs e) => Owner.OnBlameClick(sender, e);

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
            await Owner.RunUiAsync(() => Owner.BrowserFlow.OpenFileHistoryFromOverlayAsync(tab), "Open in browser");
        }
    }

    private async void OnFileHistorySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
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
}
