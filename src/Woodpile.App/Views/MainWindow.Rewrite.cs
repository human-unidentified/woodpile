using Avalonia.Controls;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private async void OnHistoryEditsClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await RunUiAsync(() => viewModel.Rewrite.OpenBackupsAsync(tab), "Backups");
        }
    }

    private async void OnRewordCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab
            && tab.CommitDetails.SelectedCommit is { } commit)
        {
            await RunUiAsync(() => viewModel.Rewrite.RewordAsync(tab, commit), "Reword commit");
        }
    }

    private async void OnFixupCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab
            && tab.CommitDetails.SelectedCommit is { } commit)
        {
            await RunUiAsync(() => viewModel.Rewrite.FixupAsync(tab, commit), "Fixup commit");
        }
    }

    private async void OnDropCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab
            && tab.CommitDetails.SelectedCommit is { } commit)
        {
            await RunUiAsync(() => viewModel.Rewrite.DropAsync(tab, commit), "Drop commit");
        }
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
