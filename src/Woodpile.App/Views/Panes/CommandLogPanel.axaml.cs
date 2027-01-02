using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The panel with the git commands that ran.</summary>
public sealed partial class CommandLogPanel : Border
{
    public CommandLogPanel() => InitializeComponent();

    protected override Type StyleKeyOverride => typeof(Border);

    internal MainWindow Owner { get; set; } = null!;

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

        await Owner.CopyTextAsync(string.Join(
            Environment.NewLine,
            items.Select(item => rows ? item.RowText : item.CopyText)));
    }

    private void OnCommandLogSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        CopyCommandButton.IsEnabled = CommandLogList.Selection.Count > 0;
    }

    private async void OnCommandLogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.C || !e.KeyModifiers.HasFlag(Shortcuts.PlatformModifier))
        {
            return;
        }

        e.Handled = true;
        var rows = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        await Owner.RunUiAsync(() => CopyCommandLogAsync(rows), rows ? "Copy row" : "Copy command");
    }

    private async void OnCopyLogCommandMenuClick(object? sender, RoutedEventArgs e) =>
        await Owner.RunUiAsync(() => CopyCommandLogAsync(rows: false), "Copy command");

    private async void OnCopyLogRowMenuClick(object? sender, RoutedEventArgs e) =>
        await Owner.RunUiAsync(() => CopyCommandLogAsync(rows: true), "Copy row");

    private void OnCloseCommandLogClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.CloseCommandLog();
        }
    }

    private async void OnCopyCommandClick(object? sender, RoutedEventArgs e) =>
        await Owner.RunUiAsync(() => CopyCommandLogAsync(rows: false), "Copy command");
}
