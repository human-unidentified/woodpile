using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The row of the repository tabs above the toolbar.</summary>
public sealed partial class RepositoryTabsView : Border
{
    public RepositoryTabsView() => InitializeComponent();

    protected override Type StyleKeyOverride => typeof(Border);

    internal MainWindow Owner { get; set; } = null!;

    private void OnTabContextRequested(object? sender, ContextRequestedEventArgs e) => Owner.OnTabContextRequested(sender, e);

    private void OnTabKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is ListBoxItem row && MainWindow.IsContextMenuKey(e))
        {
            e.Handled = true;
            row.RaiseEvent(new ContextRequestedEventArgs());
        }
    }

    private void OnOpenRepositoryClick(object? sender, RoutedEventArgs e) => Owner.OnOpenRepositoryClick(sender, e);

    private async void OnCloseTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RepoTabViewModel tab } && DataContext is MainWindowViewModel viewModel)
        {
            await Owner.RunUiAsync(() => MainWindow.RequestCloseTabAsync(viewModel, tab), "Close tab");
        }
    }
}
