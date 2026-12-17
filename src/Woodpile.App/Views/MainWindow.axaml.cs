using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Opened += async (_, _) =>
        {
            Title = $"Woodpile — {Program.StartupWatch.ElapsedMilliseconds} ms";
            if (DataContext is MainWindowViewModel viewModel)
            {
                await viewModel.InitializeAsync();
            }
        };
    }

    private async void OnOpenRepositoryClick(object? sender, RoutedEventArgs e)
    {
        var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storageProvider is null)
        {
            return;
        }

        var folders = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Open repository",
            AllowMultiple = false,
        });

        if (folders.Count == 0)
        {
            return;
        }

        var path = folders[0].Path.LocalPath;
        if (DataContext is MainWindowViewModel viewModel)
        {
            await viewModel.OpenRepositoryAsync(path);
        }
    }

    private void OnCloseTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RepoTabViewModel tab } && DataContext is MainWindowViewModel viewModel)
        {
            viewModel.CloseTab(tab);
        }
    }

    private async void OnShowCurrentBranchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await tab.SetHistoryScopeAsync(false);
        }
    }

    private async void OnShowAllBranchesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await tab.SetHistoryScopeAsync(true);
        }
    }

    private async void OnCreateBranchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        var selected = tab.SelectedCommit;
        var dialog = new BranchDialog(selected?.ShortSha);
        var result = await dialog.ShowDialog<BranchDialogResult?>(this);
        if (result is null || string.IsNullOrWhiteSpace(result.Name))
        {
            return;
        }

        var startPoint = result.UseSelectedCommit ? selected?.Sha : null;
        var error = await viewModel.CreateBranchAsync(tab, result.Name, result.Checkout, startPoint);
        if (!string.IsNullOrEmpty(error))
        {
            viewModel.StatusMessage = error;
        }
    }

    private async void OnBranchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || sender is not Button { DataContext: BranchItem branch }
            || branch.IsCurrent)
        {
            return;
        }

        var error = await viewModel.CheckoutBranchAsync(tab, branch.Name);
        if (!string.IsNullOrEmpty(error))
        {
            viewModel.StatusMessage = error;
        }
    }

    private async void OnCopyShaClick(object? sender, RoutedEventArgs e)
    {
        var sha = (DataContext as MainWindowViewModel)?.ActiveTab?.SelectedCommit?.Sha;
        if (string.IsNullOrEmpty(sha))
        {
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(sha);
        }
    }

    private async void OnRecentRepositorySelected(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox { SelectedItem: string path } listBox)
        {
            return;
        }

        listBox.SelectedItem = null;
        if (DataContext is MainWindowViewModel viewModel)
        {
            await viewModel.OpenRepositoryAsync(path);
        }
    }
}
