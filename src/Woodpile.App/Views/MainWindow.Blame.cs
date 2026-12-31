using Avalonia.Controls;
using Avalonia.Input;
using Woodpile.App.ViewModels;
using Woodpile.Git.Blame;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private async void OnBlameFileHistoryClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            await RunUiAsync(() => OpenBlameForSelectionAsync(tab), "Blame");
        }
    }

    private void AddBlameMenuItem(
        MenuFlyout flyout,
        RepoTabViewModel tab,
        FileChangeItem? change,
        CommitFileItem? commitFile,
        bool comparison)
    {
        BlameTarget? target = null;
        var header = "Blame";
        if (change is not null)
        {
            target = RepoTabViewModel.BlameTargetFor(change);
        }
        else if (commitFile is not null)
        {
            header = comparison ? "Blame at newer commit" : "Blame at this commit";
            if (tab.BlameTargetFor(commitFile) is var (commitTarget, menuText))
            {
                target = commitTarget;
                header = menuText;
            }
        }

        var menuItem = new MenuItem
        {
            Header = header,
            IsEnabled = target is not null,
            InputGesture = new KeyGesture(Key.A, Shortcuts.PlatformModifier | KeyModifiers.Shift),
        };
        if (target is not null)
        {
            menuItem.Click += async (_, _) => await RunUiAsync(() => tab.OpenBlameAsync(target), "Blame");
        }

        flyout.Items.Add(menuItem);
    }

    private async Task OpenBlameForSelectionAsync(RepoTabViewModel tab)
    {
        if (tab.IsBlameView)
        {
            return;
        }

        BlameTarget? target = null;
        if (tab.IsFileHistoryView)
        {
            target = await tab.FileHistory.ReadBlameTargetAsync();
            if (!tab.IsFileHistoryView || tab.IsBlameView)
            {
                return;
            }
        }
        else if (tab.IsChangesView)
        {
            if (tab.ToolChange is { } change)
            {
                target = RepoTabViewModel.BlameTargetFor(change);
            }
        }
        else if (!tab.CommitDetails.IsCommitFilesStale && tab.CommitDetails.SelectedCommitFile is { } file)
        {
            target = tab.BlameTargetFor(file)?.Target;
        }

        if (target is not null)
        {
            await tab.OpenBlameAsync(target);
        }
    }
}
