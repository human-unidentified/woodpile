using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private void OnWindowTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        // Tab navigation runs before the bubbling KeyDown handler, so tab switching must be intercepted here.
        if (e.Key != Key.Tab
            || e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            || !e.KeyModifiers.HasFlag(PlatformModifier)
            || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        e.Handled = true;
        SwitchTab(viewModel, e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
    }

    private async void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel)
            {
                return;
            }

            var command = ShortcutCatalog.Find(ShortcutChord.From(e));
            if (viewModel.ActiveTab is { Progress.IsVisible: true } progressTab)
            {
                if (e.Key == Key.Escape && !ShortcutFocusRule.SkipWindowKey(e, GetFocusedControl(), clearSelection: true))
                {
                    e.Handled = true;
                    if (progressTab.Progress.IsRunning)
                    {
                        await RequestProgressStopAsync(progressTab);
                    }
                    else
                    {
                        progressTab.Progress.Dismiss();
                    }

                    return;
                }

                if (e.Key == Key.Enter && !ShortcutFocusRule.SkipWindowKey(e, GetFocusedControl(), clearSelection: true))
                {
                    e.Handled = true;
                    if (!progressTab.Progress.IsRunning)
                    {
                        progressTab.Progress.Dismiss();
                    }

                    return;
                }

                if (command is not (ShortcutCommand.OpenRepository or ShortcutCommand.CloseTab or ShortcutCommand.RecentRepositories))
                {
                    return;
                }
            }

            switch (command)
            {
                case ShortcutCommand.OpenRepository:
                    e.Handled = true;
                    await OpenRepositoryPickerAsync();
                    return;
                case ShortcutCommand.RecentRepositories:
                    e.Handled = true;
                    await ShowRecentRepositoriesAsync();
                    return;
                case ShortcutCommand.CloseTab:
                    e.Handled = true;
                    await CloseActiveTabAsync(viewModel);
                    return;
                case ShortcutCommand.Blame:
                    e.Handled = true;
                    if (viewModel.ActiveTab is { } blameTab && !IsKeyInOutdatedDiff(blameTab))
                    {
                        await OpenBlameForSelectionAsync(blameTab);
                    }

                    return;
                case ShortcutCommand.Fetch:
                    e.Handled = true;
                    RunTabShortcut(viewModel, e);
                    return;
                case ShortcutCommand.Pull:
                    e.Handled = true;
                    RunTabShortcut(viewModel, e);
                    return;
                case ShortcutCommand.Push:
                    e.Handled = true;
                    RunTabShortcut(viewModel, e);
                    return;
                case ShortcutCommand.UpdateAll:
                    e.Handled = true;
                    RunTabShortcut(viewModel, e);
                    return;
                case ShortcutCommand.StageAll:
                    e.Handled = true;
                    RunTabShortcut(viewModel, e);
                    return;
                case ShortcutCommand.GoToCommitMessage:
                    e.Handled = true;
                    RunTabShortcut(viewModel, e);
                    return;
                case ShortcutCommand.ExternalDiff:
                    e.Handled = true;
                    if (viewModel.ActiveTab is { } diffTab && !IsKeyInOutdatedDiff(diffTab))
                    {
                        await OpenExternalDiffForSelectionAsync(diffTab);
                    }

                    return;
                case ShortcutCommand.Find:
                    FindShortcut.Find(viewModel, GetFocusedControl(), BlameHost, HistoryGrid.SearchBox);
                    e.Handled = true;
                    return;
                case ShortcutCommand.BrowseFiles:
                    e.Handled = true;
                    if (viewModel is { CanRunCommands: true, ActiveTab: { } browseTab })
                    {
                        OpenBrowserWindow(browseTab);
                    }

                    return;
                case ShortcutCommand.ShowChanges:
                    e.Handled = true;
                    if (viewModel is { CanRunCommands: true, ActiveTab: { } changesTab })
                    {
                        changesTab.ShowWorkspace(changes: true);
                    }

                    return;
                case ShortcutCommand.ShowHistory:
                    e.Handled = true;
                    if (viewModel is { CanRunCommands: true, ActiveTab: { } historyTab })
                    {
                        historyTab.ShowWorkspace(changes: false);
                    }

                    return;
                case ShortcutCommand.SwitchBranch:
                    ShowBranchPicker(StatusBarHost.BranchButton);
                    e.Handled = true;
                    return;
                case ShortcutCommand.ToggleSidebar:
                    var next = viewModel.SidebarMode == SidebarMode.Pinned ? SidebarMode.AutoHide : SidebarMode.Pinned;
                    SwitchSidebarMode(viewModel, next);
                    e.Handled = true;
                    return;
                case ShortcutCommand.LayoutBottom:
                    SwitchLayout(viewModel, LayoutMode.Bottom);
                    e.Handled = true;
                    return;
                case ShortcutCommand.LayoutRight:
                    SwitchLayout(viewModel, LayoutMode.Right);
                    e.Handled = true;
                    return;
                case ShortcutCommand.LayoutOff:
                    SwitchLayout(viewModel, LayoutMode.Off);
                    e.Handled = true;
                    return;
                case ShortcutCommand.Refresh:
                    e.Handled = true;
                    await RefreshActiveTabAsync(viewModel);
                    return;
            }

            if (ShortcutFocusRule.SkipWindowKey(e, GetFocusedControl()))
            {
                return;
            }

            if (e.Key == Key.Escape && viewModel.ActiveTab is { IsBlameView: true } blameOpenTab)
            {
                blameOpenTab.LeaveBlame();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && viewModel.ActiveTab is { IsFileHistoryView: true } fileHistoryTab)
            {
                fileHistoryTab.FileHistory.Close();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && _sidebarOverlayOpen)
            {
                _sidebarOverlayOpen = false;
                ApplySidebarMode(viewModel.SidebarMode);
                e.Handled = true;
                return;
            }
        }, "Keyboard shortcut");
    }

    private void OnFindClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            _findShortcut.FromMenu(viewModel, BlameHost, HistoryGrid.SearchBox);
        }
    }

    // A key in a diff pane means the file that it shows. The selection can be another file by now.
    private bool IsKeyInOutdatedDiff(RepoTabViewModel tab) =>
        tab.IsShownDiffOutdated && FindVisualAncestor<DiffViewControl>(GetFocusedControl()) is not null;

    private void RunTabShortcut(MainWindowViewModel viewModel, KeyEventArgs e)
    {
        if (!viewModel.CanRunCommands || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.F:
                OnFetchClick(this, e);
                break;
            case Key.L:
                OnPullClick(this, e);
                break;
            case Key.P:
                OnPushClick(this, e);
                break;
            case Key.U:
                OnUpdateAllClick(this, e);
                break;
            case Key.S when tab.HasUnstagedChanges:
                OnStageAllClick(this, e);
                break;
            case Key.M:
                FocusCommitMessage(tab);
                break;
        }
    }

    private void OnGoToCommitMessageClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { CanRunCommands: true, ActiveTab: { } tab })
        {
            FocusCommitMessage(tab);
        }
    }

    private void FocusCommitMessage(RepoTabViewModel tab)
    {
        tab.ShowWorkspace(changes: true);
        Dispatcher.UIThread.Post(
            ChangesOverlay.FocusCommitMessage,
            DispatcherPriority.Loaded);
    }

    private static KeyModifiers PlatformModifier => Shortcuts.PlatformModifier;

    // Clicks and key presses in this window.
    internal int UserInputCount { get; private set; }

    // A modifier alone does nothing, so it does not count.
    private void OnAnyKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin))
        {
            UserInputCount++;
        }
    }

    internal Control? GetFocusedControl() =>
        TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;

    internal bool IsFocusInside(Control control) =>
        GetFocusedControl() is { } focused && IsWithin(focused, control);

    internal static T? FindVisualAncestor<T>(Control? control) where T : Control
    {
        for (Visual? visual = control; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is T match)
            {
                return match;
            }
        }

        return null;
    }

    internal static bool IsContextMenuKey(KeyEventArgs e) =>
        (e.Key == Key.Apps && e.KeyModifiers == KeyModifiers.None)
        || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift);

    internal static bool IsWithin(Control? control, Control ancestor)
    {
        Visual? current = control;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = current.GetVisualParent();
        }

        return false;
    }
}
