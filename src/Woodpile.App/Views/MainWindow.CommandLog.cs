using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private List<CommandLogItem> SelectedCommandLogItems()
    {
        var selected = CommandLogList.Selection.SelectedItems.OfType<CommandLogItem>().ToHashSet();
        return CommandLogList.Items.OfType<CommandLogItem>().Where(selected.Contains).ToList();
    }

    private async Task CopyCommandLogAsync(bool rows)
    {
        var items = SelectedCommandLogItems();
        if (items.Count == 0)
        {
            return;
        }

        await CopyTextAsync(string.Join(
            Environment.NewLine,
            items.Select(item => rows ? item.RowText : item.CopyText)));
    }

    private void OnCommandLogSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        CopyCommandButton.IsEnabled = CommandLogList.Selection.Count > 0;
    }

    private async void OnCommandLogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.C || !e.KeyModifiers.HasFlag(PlatformModifier))
        {
            return;
        }

        e.Handled = true;
        var rows = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        await RunUiAsync(() => CopyCommandLogAsync(rows), rows ? "Copy row" : "Copy command");
    }

    private async void OnCopyLogCommandMenuClick(object? sender, RoutedEventArgs e) =>
        await RunUiAsync(() => CopyCommandLogAsync(rows: false), "Copy command");

    private async void OnCopyLogRowMenuClick(object? sender, RoutedEventArgs e) =>
        await RunUiAsync(() => CopyCommandLogAsync(rows: true), "Copy row");

    private void ApplyCommandLogRow(bool visible)
    {
        if (RootGrid.RowDefinitions.Count < 7)
        {
            return;
        }

        var row = RootGrid.RowDefinitions[5];
        var windowHeight = Bounds.Height > 0
            ? Bounds.Height
            : (DataContext as MainWindowViewModel)?.WindowHeight ?? 800;
        // The window grows with the log, so the history and the details keep their own minimum height.
        var spaceForLog = windowHeight - _baseMinHeight - LayoutLimits.SplitterSize;
        var maxHeight = Math.Max(CommandLogFloorHeight, Math.Min(windowHeight * CommandLogMaxHeightRatio, spaceForLog));
        MinHeight = visible
            ? _baseMinHeight + CommandLogFloorHeight + LayoutLimits.SplitterSize
            : _baseMinHeight;
        if (visible)
        {
            row.MinHeight = CommandLogFloorHeight;
            row.MaxHeight = maxHeight;
            row.Height = new GridLength(Math.Min(Math.Max(CommandLogFloorHeight, _commandLogHeight), maxHeight));
        }
        else
        {
            if (row.ActualHeight > 0)
            {
                _commandLogHeight = Math.Min(row.ActualHeight, maxHeight);
            }

            row.MinHeight = 0;
            row.MaxHeight = double.PositiveInfinity;
            row.Height = new GridLength(0);
        }
    }

    private void OnToggleCommandLogClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.ToggleCommandLog();
        }
    }

    private void OnCloseCommandLogClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.CloseCommandLog();
        }
    }

    private async void OnCopyCommandClick(object? sender, RoutedEventArgs e) =>
        await RunUiAsync(() => CopyCommandLogAsync(rows: false), "Copy command");
}
