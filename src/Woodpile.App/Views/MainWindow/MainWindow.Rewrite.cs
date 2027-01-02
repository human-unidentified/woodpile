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

    private async void OnInteractiveRebaseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await RunUiAsync(() => viewModel.Rewrite.RebaseInteractivelyAsync(tab, null), "Interactive rebase");
        }
    }

    private async void OnSnapshotsClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await RunUiAsync(() => viewModel.SnapshotList.OpenAsync(tab), "Snapshots");
        }
    }

    private async void OnLostFoundClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await RunUiAsync(() => viewModel.LostFound.OpenAsync(tab), "Lost & found");
        }
    }

    internal async void OnRewordCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab
            && tab.CommitDetails.SelectedCommit is { } commit)
        {
            await RunUiAsync(() => viewModel.Rewrite.RewordAsync(tab, commit), "Reword commit");
        }
    }

    internal async void OnFixupCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab
            && tab.CommitDetails.SelectedCommit is { } commit)
        {
            await RunUiAsync(() => viewModel.Rewrite.FixupAsync(tab, commit), "Fixup commit");
        }
    }

    internal async void OnDropCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab
            && tab.CommitDetails.SelectedCommit is { } commit)
        {
            await RunUiAsync(() => viewModel.Rewrite.DropAsync(tab, commit), "Drop commit");
        }
    }
}
