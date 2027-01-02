using Avalonia.Controls;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The page of a window with no open repository.</summary>
public sealed partial class EmptyStateView : Border
{
    private const double RecentListMinMaxHeight = 180;

    public EmptyStateView() => InitializeComponent();

    protected override Type StyleKeyOverride => typeof(Border);

    internal MainWindow Owner { get; set; } = null!;

    internal void LimitRecentListHeight(double limit) =>
        RecentList.MaxHeight = Math.Max(RecentListMinMaxHeight, limit);

    private void OnOpenRepositoryClick(object? sender, RoutedEventArgs e) => Owner.OnOpenRepositoryClick(sender, e);

    private async void OnRecentRepositorySelected(object? sender, SelectionChangedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (sender is not ListBox { SelectedItem: RecentRepoItem item } listBox)
            {
                return;
            }

            listBox.SelectedItem = null;
            if (DataContext is MainWindowViewModel viewModel)
            {
                await viewModel.RecentFlow.OpenAsync(item.Path);
            }
        }, "Open repository");
    }

    private async void OnRetryFailedRepositoryClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (sender is Button { DataContext: FailedRepositoryItem item } && DataContext is MainWindowViewModel viewModel)
            {
                await viewModel.RetryFailedRepositoryAsync(item);
            }
        }, "Open repository");
    }

    private void OnRemoveFailedRepositoryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: FailedRepositoryItem item } && DataContext is MainWindowViewModel viewModel)
        {
            viewModel.RemoveFailedRepository(item);
        }
    }
}
