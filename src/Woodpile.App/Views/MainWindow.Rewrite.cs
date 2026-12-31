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

    private async void OnDiscardCopiesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await RunUiAsync(() => viewModel.DiscardCopies.OpenAsync(tab), "Discard copies");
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

}
