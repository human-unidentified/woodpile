using Avalonia.Controls;
using Avalonia.Input;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Flows;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.Views;

/// <summary>The file actions that the menus of the main window and the commit window share.</summary>
internal sealed class FileMenu(MenuFlyout flyout, Func<Func<Task>, string, Task> run)
{
    public MenuItem Add(string header, Func<Task> action, string tip, string? blockedReason)
    {
        var menuItem = new MenuItem { Header = header, IsEnabled = blockedReason is null };
        ToolTip.SetTip(menuItem, blockedReason ?? tip);
        if (blockedReason is not null)
        {
            ToolTip.SetShowOnDisabled(menuItem, true);
        }

        menuItem.Click += async (_, _) => await run(action, header);
        flyout.Items.Add(menuItem);
        return menuItem;
    }

    public void OpenSnapshot(FileActionsFlow actions, RepoSession session, RepositoryFileSnapshot snapshot, CancellationToken token) =>
        Add(
            "Open",
            () => actions.OpenHistoricalAsync(session, snapshot, token),
            "Save a temporary copy of the file at this commit and open it with the default app. A Git LFS file opens as its pointer file, not its content. Potentially executable files and unknown file types ask for confirmation.",
            DisabledActionRules.OpenSnapshotBlockedReason(snapshot));

    public void CopyPath(string path, Func<string, Task> copyText) =>
        Add("Copy path", () => copyText(path), "Copy the repository-relative path of this file.", null);

    public void FileHistoryAtCommit(
        RepoBrowserFileFlow browser,
        RepoTabViewModel tab,
        string? commitSha,
        string path,
        TreeEntryKind kind,
        bool comparison)
    {
        var blocked = DisabledActionRules.FileHistoryAtCommitBlockedReason(comparison, commitSha is not null);
        const string Header = "File history at this commit in Browse files";
        var menuItem = new MenuItem { Header = Header, IsEnabled = blocked is null };
        menuItem.Click += async (_, _) =>
            await run(() => browser.OpenFileHistoryAtCommitAsync(tab, commitSha ?? string.Empty, path, kind), Header);
        flyout.Items.Add(menuItem);
        MainWindow.SetDisabledHint(menuItem, blocked);
    }

    public void ExternalDiff(ExternalDiffRequest? request, Func<ExternalDiffRequest, Task> open)
    {
        var menuItem = new MenuItem
        {
            Header = "External diff",
            InputGesture = new KeyGesture(Key.D, Shortcuts.PlatformModifier),
            IsEnabled = request is not null,
        };
        MainWindow.SetDisabledHint(menuItem, request is null ? "There is no diff to open for this file." : null);
        if (request is not null)
        {
            menuItem.Click += async (_, _) => await run(() => open(request), "External diff");
        }

        flyout.Items.Add(menuItem);
    }
}
