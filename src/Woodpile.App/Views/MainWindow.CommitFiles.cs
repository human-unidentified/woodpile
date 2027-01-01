using Avalonia.Controls;
using Avalonia.Input;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private readonly CommitFilesListSync _commitFiles;

    private void OnCommitFilesSelectionChanged(object? _, SelectionChangedEventArgs _1)
    {
        // A tab switch changes the items of the list before the window moves to the new tab.
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab } && ReferenceEquals(tab, _historySelectionTab))
        {
            _commitFiles.OnSelectionChanged();
        }
    }

    private async void OnCommitFilesKeyDown(object? sender, KeyEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not ListBox list || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = CommitTree(tab) is { } tree && HandleTreeKey(tree, e.Source, e.Key);
                return;
            }

            if (!e.KeyModifiers.HasFlag(PlatformModifier)
                || e.KeyModifiers.HasFlag(KeyModifiers.Shift)
                || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            {
                return;
            }

            if (e.Key == Key.A)
            {
                e.Handled = true;
                list.SelectAll();
                return;
            }

            if (e.Key == Key.C)
            {
                var paths = tab.CommitDetails.SelectedCommitFiles.Select(file => file.Path).ToList();
                if (paths.Count > 0)
                {
                    e.Handled = true;
                    await CopyTextAsync(string.Join(Environment.NewLine, paths));
                }
            }
        }, "Commit files");
    }
}
