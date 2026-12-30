using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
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

            var modifier = PlatformModifier;
            if (viewModel.ActiveTab is { Progress.IsVisible: true } progressTab)
            {
                if (e.Key == Key.Escape && !ShortcutFocusRule.SkipProgressKey(e, GetFocusedControl()))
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

                if (e.Key == Key.Enter && !ShortcutFocusRule.SkipProgressKey(e, GetFocusedControl()))
                {
                    e.Handled = true;
                    if (!progressTab.Progress.IsRunning)
                    {
                        progressTab.Progress.Dismiss();
                    }

                    return;
                }

                if (e.KeyModifiers != modifier || (e.Key != Key.T && e.Key != Key.W))
                {
                    return;
                }
            }

            if (e.KeyModifiers.HasFlag(modifier))
            {
                var hasShift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                var hasAlt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
                if (e.Key == Key.T && !hasShift && !hasAlt)
                {
                    e.Handled = true;
                    await OpenRepositoryPickerAsync();
                    return;
                }

                if (e.Key == Key.W && !hasShift && !hasAlt)
                {
                    e.Handled = true;
                    await CloseActiveTabAsync(viewModel);
                    return;
                }

                if (e.Key == Key.A && hasShift && !hasAlt)
                {
                    e.Handled = true;
                    if (viewModel.ActiveTab is { } blameTab && !IsKeyInOutdatedDiff(blameTab))
                    {
                        await OpenBlameForSelectionAsync(blameTab);
                    }

                    return;
                }

                if (hasShift && !hasAlt && e.Key is Key.F or Key.L or Key.P or Key.S or Key.M)
                {
                    e.Handled = true;
                    RunTabShortcut(viewModel, e);
                    return;
                }

                if (e.Key == Key.D && !hasShift && !hasAlt)
                {
                    e.Handled = true;
                    if (viewModel.ActiveTab is { } diffTab && !IsKeyInOutdatedDiff(diffTab))
                    {
                        await OpenExternalDiffForSelectionAsync(diffTab);
                    }

                    return;
                }

                if (e.Key == Key.F && !hasShift && !hasAlt)
                {
                    if (viewModel.ActiveTab is { IsBlameView: true })
                    {
                        e.Handled = true;
                        BlameHost.OpenFind();
                        return;
                    }

                    if (viewModel.ActiveTab is { } searchTab)
                    {
                        searchTab.IsChangesView = false;
                        searchTab.FileHistory.Close();
                    }

                    SearchBox.Focus();
                    SearchBox.SelectAll();
                    e.Handled = true;
                    return;
                }

                if (e.Key == Key.E && hasShift && !hasAlt)
                {
                    e.Handled = true;
                    if (viewModel is { CanRunCommands: true, ActiveTab: { } browseTab })
                    {
                        OpenBrowserWindow(browseTab);
                    }

                    return;
                }

                if ((e.Key is Key.G or Key.H) && hasShift && !hasAlt)
                {
                    e.Handled = true;
                    if (viewModel is { CanRunCommands: true, ActiveTab: { } workspaceTab })
                    {
                        workspaceTab.ShowWorkspace(changes: e.Key == Key.G);
                    }

                    return;
                }

                if (e.Key == Key.B && hasShift && !hasAlt)
                {
                    ShowBranchPicker(BranchButton);
                    e.Handled = true;
                    return;
                }

                if (e.Key == Key.B && !hasShift && !hasAlt)
                {
                    var next = viewModel.SidebarMode == SidebarMode.Pinned ? SidebarMode.AutoHide : SidebarMode.Pinned;
                    SwitchSidebarMode(viewModel, next);
                    e.Handled = true;
                    return;
                }

                if ((e.Key is Key.D1 or Key.NumPad1) && !hasShift && !hasAlt)
                {
                    SwitchLayout(viewModel, LayoutMode.Bottom);
                    e.Handled = true;
                    return;
                }

                if ((e.Key is Key.D2 or Key.NumPad2) && !hasShift && !hasAlt)
                {
                    SwitchLayout(viewModel, LayoutMode.Right);
                    e.Handled = true;
                    return;
                }

                if ((e.Key is Key.D3 or Key.NumPad3) && !hasShift && !hasAlt)
                {
                    SwitchLayout(viewModel, LayoutMode.Off);
                    e.Handled = true;
                    return;
                }
            }

            if (e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                await RefreshActiveTabAsync(viewModel);
                return;
            }

            if (e.Key == Key.Escape && viewModel.ActiveTab is { IsBlameView: true } blameOpenTab)
            {
                blameOpenTab.CloseBlame();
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

            if (e.Key == Key.Escape && _currentLayout == LayoutMode.Off && _offDetailsOpen)
            {
                _offDetailsOpen = false;
                ApplyLayout(_currentLayout);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && _currentLayout == LayoutMode.Off && viewModel.ActiveTab?.CommitDetails.SelectedCommit is not null)
            {
                _offDetailsOpen = true;
                ApplyLayout(_currentLayout);
                e.Handled = true;
            }
        }, "Keyboard shortcut");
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
            () => CommitMessageBox.Focus(NavigationMethod.Tab),
            DispatcherPriority.Loaded);
    }

    private static KeyModifiers PlatformModifier => Shortcuts.PlatformModifier;
}
