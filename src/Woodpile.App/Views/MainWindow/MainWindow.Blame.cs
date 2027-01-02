using Avalonia.Controls;
using Avalonia.Input;
using Woodpile.App.ViewModels;
using Woodpile.Git.Blame;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    internal async void OnBlameClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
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

        var path = change?.Path ?? commitFile?.Path;
        var menuItem = new MenuItem
        {
            Header = header,
            IsEnabled = target is not null,
            [ToolTip.TipProperty] = target is not null ? null
                : change is not null ? tab.ChangeBlameToolTip
                : tab.CommitDetails.BlameToolTip,
            [ToolTip.ShowOnDisabledProperty] = true,
            InputGesture = new KeyGesture(Key.A, Shortcuts.PlatformModifier | KeyModifiers.Shift),
        };
        if (target is not null && path is not null)
        {
            menuItem.Click += async (_, _) => await RunUiAsync(() => tab.OpenBlameForFileAsync(path), "Blame");
        }

        flyout.Items.Add(menuItem);
    }

    private async Task OpenBlameForSelectionAsync(RepoTabViewModel tab)
    {
        if (tab.IsBlameView)
        {
            return;
        }

        if (tab.IsFileHistoryView)
        {
            var target = await tab.FileHistory.ReadBlameTargetAsync();
            if (target is not null && tab.IsFileHistoryView && !tab.IsBlameView)
            {
                await tab.OpenBlameAsync(target);
            }

            return;
        }

        string? path = null;
        if (tab.IsChangesView)
        {
            path = tab.CanBlameSelectedChange ? tab.ToolChange?.Path : null;
        }
        else if (!tab.CommitDetails.IsCommitFilesStale && tab.CommitDetails.CanBlameSelectedFile)
        {
            path = tab.CommitDetails.SelectedCommitFile?.Path;
        }

        if (path is not null)
        {
            await tab.OpenBlameForFileAsync(path);
        }
    }
}
