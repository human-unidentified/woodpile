using Avalonia.Controls;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The banner of an unfinished merge, rebase or cherry-pick, with its conflicted files.</summary>
public sealed partial class OperationBannerView : Border
{
    public OperationBannerView() => InitializeComponent();

    protected override Type StyleKeyOverride => typeof(Border);

    internal MainWindow Owner { get; set; } = null!;

    internal void LimitConflictListHeight(double height) => ConflictFilesList.MaxHeight = height;

    private async void OnOperationAbortClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Conflicts.AbortAsync(tab);
            }
        }, "Abort operation");
    }

    private async void OnOperationSkipClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Conflicts.SkipAsync(tab);
            }
        }, "Skip operation");
    }

    private async void OnOperationContinueClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await viewModel.Conflicts.ContinueAsync(tab);
            }
        }, "Continue operation");
    }

    private void OnConflictOpenEditorClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ConflictFileItem item }
            && DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab)
        {
            try
            {
                Owner.Shell.OpenInEditor(viewModel.EditorCommand, Path.Combine(tab.RepoPath, item.Path));
            }
            catch (Exception exception)
            {
                viewModel.StatusMessage = ViewErrors.Failed("Could not open the editor. Check the editor command in Settings.", exception);
            }
        }
    }

    private async void OnConflictOursClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (sender is Control { DataContext: ConflictFileItem item }
                && DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
            {
                await viewModel.Conflicts.UseOursAsync(tab, item);
            }
        }, "Resolve conflict");
    }

    private async void OnConflictTheirsClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (sender is Control { DataContext: ConflictFileItem item }
                && DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
            {
                await viewModel.Conflicts.UseTheirsAsync(tab, item);
            }
        }, "Resolve conflict");
    }

    private async void OnConflictResolveClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (sender is Control { DataContext: ConflictFileItem item }
                && DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
            {
                await viewModel.Conflicts.MarkResolvedAsync(tab, item);
            }
        }, "Resolve conflict");
    }

    private async void OnConflictUndoClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (sender is Control { DataContext: ConflictFileItem item }
                && DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
            {
                await viewModel.Conflicts.UndoResolvedAsync(tab, item);
            }
        }, "Undo resolve");
    }

    private async void OnConflictMergeToolClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (sender is Button { DataContext: ConflictFileItem item }
                && DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await Owner.OpenMergeToolAsync(tab, item);
            }
        }, "Merge tool");
    }
}
