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
}
