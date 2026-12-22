using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Shell;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private void OnWorkingDiffSelectionChanged(object? sender, EventArgs e)
    {
        if (sender is DiffViewControl view && DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.SetWorkingDiffSelection(view.SelectedLineIndexes);
        }
    }

    private void OnShowChangesClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.ShowWorkspace(changes: true);
        }
    }

    private void OnShowHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.ShowWorkspace(changes: false);
        }
    }

    private void OnAmendLastCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.Amend = true;
        }
    }

    private async void OnChangeToggleStageClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab }
                && sender is CheckBox { DataContext: FileChangeItem item })
            {
                var selected = tab.SelectedChanges;
                if (selected.Count > 1 && selected.Contains(item))
                {
                    await ToggleStageFilesAsync(tab, selected);
                }
                else
                {
                    await ToggleStageFileAsync(tab, item);
                }
            }
        }, "Update staging");
    }

    private async void OnStageSelectedChangeClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            var items = GetSelectedChangeItems(tab);
            if (items.Count == 0 && tab.SelectedChange is { } item)
            {
                items.Add(item);
            }

            if (items.Count > 0)
            {
                await ToggleStageFilesAsync(tab, items);
            }
        }, "Update staging");
    }

    private async Task ToggleStageFileAsync(RepoTabViewModel tab, FileChangeItem item) =>
        await ToggleStageFilesAsync(tab, [item]);

    private async Task ToggleStageFilesAsync(RepoTabViewModel tab, IReadOnlyList<FileChangeItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var paths = items.Select(item => item.Path).ToList();
        if (items[0].IsStaged)
        {
            var title = items.Count > 1 ? "Unstage files" : "Unstage file";
            await RunQuietAsync(tab, title, token => tab.UnstageFilesAsync(paths, cancellationToken: token));
        }
        else
        {
            var title = items.Count > 1 ? "Stage files" : "Stage file";
            await RunQuietAsync(tab, title, token => tab.StageFilesAsync(paths, cancellationToken: token));
        }
    }

    private void OnCommitFilesSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox list || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
        {
            return;
        }

        var selected = new List<CommitFileItem>();
        if (list.SelectedItems is { } selectedItems)
        {
            var set = selectedItems.OfType<CommitFileItem>().ToHashSet();
            foreach (var item in tab.CommitFiles)
            {
                if (set.Contains(item))
                {
                    selected.Add(item);
                }
            }
        }

        tab.SetSelectedCommitFiles(selected);
    }

    private void OnChangesListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingChangeSelection
            || sender is not ListBox list
            || DataContext is not MainWindowViewModel { ActiveTab: { } tab }
            || tab.IsApplyingStatus)
        {
            return;
        }

        _syncingChangeSelection = true;
        try
        {
            var other = ReferenceEquals(list, StagedChangesList) ? UnstagedChangesList : StagedChangesList;
            if (list.SelectedItems is { Count: > 0 })
            {
                other.UnselectAll();
            }

            var selected = new List<FileChangeItem>();
            if (list.SelectedItems is { } selectedItems)
            {
                var set = selectedItems.OfType<FileChangeItem>().ToHashSet();
                foreach (var item in list.Items.OfType<FileChangeItem>())
                {
                    if (set.Contains(item))
                    {
                        selected.Add(item);
                    }
                }
            }

            tab.SelectedChangeCount = selected.Count;
            tab.SelectedChangesAllUntracked = selected.Count > 0 && selected.All(item => item.Status == '?');
            var added = e.AddedItems.OfType<FileChangeItem>().LastOrDefault();
            var primary = tab.SelectedChange;
            if (added is not null)
            {
                primary = added;
            }
            else if (selected.Count == 0)
            {
                primary = null;
            }
            else if (primary is null || !selected.Contains(primary))
            {
                primary = selected[^1];
            }

            tab.SetSelectedChanges(selected, primary);
        }
        finally
        {
            _syncingChangeSelection = false;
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
                var paths = tab.SelectedCommitFiles.Select(file => file.Path).ToList();
                if (paths.Count > 0)
                {
                    e.Handled = true;
                    await CopyTextAsync(string.Join(Environment.NewLine, paths));
                }
            }
        }, "Commit files");
    }

    private async void OnChangesListKeyDown(object? sender, KeyEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (e.KeyModifiers.HasFlag(PlatformModifier)
                && !e.KeyModifiers.HasFlag(KeyModifiers.Shift)
                && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            {
                if (e.Key == Key.A && sender is ListBox list)
                {
                    e.Handled = true;
                    list.SelectAll();
                    return;
                }

                if (e.Key == Key.C)
                {
                    var paths = tab.SelectedChanges.Select(item => item.Path).ToList();
                    if (paths.Count > 0)
                    {
                        e.Handled = true;
                        await CopyTextAsync(string.Join(Environment.NewLine, paths));
                    }
                }

                return;
            }

            if (e.KeyModifiers != KeyModifiers.None)
            {
                return;
            }

            if (e.Key == Key.Delete)
            {
                var selected = GetSelectedChangeItems(tab);
                if (selected.Count == 0 && GetFocusedChangeItem() is { } focusedDeleteItem)
                {
                    selected.Add(focusedDeleteItem);
                }

                if (selected.Count == 0)
                {
                    return;
                }

                e.Handled = true;
                await DiscardSelectedChangeAsync(tab, selected);
                return;
            }

            if (e.Key != Key.Space)
            {
                return;
            }

            var items = GetSelectedChangeItems(tab);
            if (items.Count == 0 && GetFocusedChangeItem() is { } focusedItem)
            {
                items.Add(focusedItem);
            }

            if (items.Count == 0)
            {
                return;
            }

            e.Handled = true;
            var sourceList = sender as ListBox;
            await ToggleStageFilesAsync(tab, items);
            if (sourceList is not null)
            {
                DispatcherTimer.RunOnce(
                    () =>
                    {
                        if (DataContext is not MainWindowViewModel viewModel || !ReferenceEquals(viewModel.ActiveTab, tab))
                        {
                            return;
                        }

                        if ((sourceList.IsEffectivelyVisible && FocusFirstChangeItem(sourceList))
                            || !CommitMessageBox.IsEffectivelyVisible)
                        {
                            return;
                        }

                        CommitMessageBox.Focus(NavigationMethod.Tab);
                    },
                    TimeSpan.FromMilliseconds(100));
            }
        }, "Changes");
    }

    private void FocusChangesList()
    {
        if (!FocusFirstChangeItem(UnstagedChangesList) && !FocusFirstChangeItem(StagedChangesList))
        {
            CommitMessageBox.Focus(NavigationMethod.Tab);
        }
    }

    private static bool FocusFirstChangeItem(ListBox list)
    {
        if (list.ItemCount == 0 || !list.IsEffectivelyVisible)
        {
            return false;
        }

        list.SelectedIndex = 0;
        var container = list.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault();
        container?.Focus(NavigationMethod.Tab);
        return container is not null;
    }

    private FileChangeItem? GetFocusedChangeItem()
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        for (Visual? visual = focused; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is ListBoxItem { DataContext: FileChangeItem item })
            {
                return item;
            }
        }

        return null;
    }

    private List<FileChangeItem> GetSelectedChangeItems(RepoTabViewModel tab)
    {
        var items = new List<FileChangeItem>();
        if (DataContext is not MainWindowViewModel viewModel || !ReferenceEquals(viewModel.ActiveTab, tab))
        {
            return items;
        }

        Collect(StagedChangesList, items);
        Collect(UnstagedChangesList, items);
        return items;

        static void Collect(ListBox list, List<FileChangeItem> target)
        {
            if (list.SelectedItems is not { } selected)
            {
                return;
            }

            foreach (var item in selected)
            {
                if (item is FileChangeItem change)
                {
                    target.Add(change);
                }
            }
        }
    }

    private async void OnStageHunkRequested(object? sender, HunkItem hunk)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab } && tab.CaptureShownDiff() is { } shown)
            {
                await RunShownDiffAsync(tab, "Apply hunk", AppliedVerb(shown), token => tab.ApplyHunkAsync(shown, hunk.Index, token));
            }
        }, "Apply hunk");
    }

    private async void OnApplySelectedLinesClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab } && tab.CanApplySelectedLines)
            {
                await ApplySelectedLinesAsync(tab);
            }
        }, "Apply selected lines");
    }

    private async void OnStageSelectedLinesRequested(object? sender, EventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab } viewModel || !tab.HasSelectedLines)
            {
                return;
            }

            if (tab.PartialActionsBlockedReason is { } reason)
            {
                viewModel.StatusMessage = reason;
            }
            else
            {
                await ApplySelectedLinesAsync(tab);
            }
        }, "Apply selected lines");
    }

    private async Task ApplySelectedLinesAsync(RepoTabViewModel tab)
    {
        if (tab.CaptureShownDiff() is { SelectedLines.Count: > 0 } shown)
        {
            await RunShownDiffAsync(tab, "Apply selected lines", AppliedVerb(shown), token => tab.ApplySelectedLinesAsync(shown, token));
        }
    }

    private static string AppliedVerb(ShownDiff shown) => shown.Change.IsStaged ? "unstaged" : "staged";

    private async Task RunShownDiffAsync(RepoTabViewModel tab, string title, string verb, Func<CancellationToken, Task<bool>> operation)
    {
        var done = true;
        await RunQuietAsync(tab, title, async token => done = await operation(token));
        if (!done && DataContext is MainWindowViewModel viewModel && ReferenceEquals(viewModel.ActiveTab, tab))
        {
            viewModel.StatusMessage = $"The file changed. Nothing was {verb}.";
        }
    }

    private async void OnDiscardSelectedLinesClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab }
                || !tab.CanDiscardSelectedLines
                || tab.CaptureShownDiff() is not { SelectedLines.Count: > 0 } shown)
            {
                return;
            }

            var count = tab.SelectedWorkingDiffLinesCount;
            var noun = count == 1 ? "line" : "lines";
            var confirm = await new ConfirmDialog(
                "Discard selected lines",
                $"Discard {count} selected {noun} in '{shown.Change.Path}'? This cannot be undone.",
                count == 1 ? "Your edits in this line will be lost." : "Your edits in these lines will be lost.",
                "Discard",
                dangerous: true).ShowDialog<bool>(this);
            if (confirm)
            {
                await RunShownDiffAsync(tab, "Discard selected lines", "discarded", token => tab.DiscardSelectedLinesAsync(shown, token));
            }
        }, "Discard selected lines");
    }

    private async void OnDiscardChangeClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            var items = GetSelectedChangeItems(tab);
            if (items.Count == 0 && tab.SelectedChange is { } single)
            {
                items.Add(single);
            }

            if (items.Count > 0)
            {
                await DiscardSelectedChangeAsync(tab, items);
            }
        }, "Discard");
    }

    private async Task DiscardSelectedChangeAsync(RepoTabViewModel tab, IReadOnlyList<FileChangeItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        if (items.Any(item => item.IsStaged))
        {
            await new ErrorDialog("Discard", "Unstage staged files before discarding them.").ShowDialog(this);
            return;
        }

        // The list is read before the question, so a file that appears later is not deleted.
        var untrackedFiles = new List<string>();
        var untrackedFolders = new List<string>();
        foreach (var item in items.Where(item => item.Status == '?'))
        {
            if (item.Path.EndsWith('/') || item.Path.EndsWith('\\'))
            {
                untrackedFiles.AddRange(await tab.Session.ReadUntrackedFilesAsync(item.Path));
                untrackedFolders.Add(item.Path);
            }
            else
            {
                untrackedFiles.Add(item.Path);
            }
        }

        var untrackedFileCount = untrackedFiles.Count;
        var allUntracked = items.All(item => item.Status == '?');
        var trashName = PlatformShell.TrashName;
        string title;
        string question;
        string detailText;
        string confirmText;
        bool dangerous;
        IReadOnlyList<string>? listedItems = null;
        if (allUntracked)
        {
            title = untrackedFileCount == 1 ? "Delete file" : "Delete files";
            question = untrackedFileCount == 1
                ? $"Delete '{items[0].Path}'?"
                : $"Delete {untrackedFileCount} files?";
            detailText = $"Files are moved to the {trashName}.";
            confirmText = $"Move to {trashName}";
            dangerous = false;
            if (untrackedFileCount != 1)
            {
                listedItems = items.Select(item => item.Path).ToList();
            }
        }
        else
        {
            title = "Discard changes";
            var discardCount = items.Count(item => item.Status != '?');
            var trashNote = untrackedFileCount > 0
                ? (untrackedFileCount == 1
                    ? $"1 untracked file is moved to the {trashName}."
                    : $"{untrackedFileCount} untracked files are moved to the {trashName}.")
                : string.Empty;
            question = items.Count == 1 && untrackedFileCount == 0
                ? $"Discard changes to '{items[0].Path}'?"
                : $"Discard changes to {discardCount} changed {(discardCount == 1 ? "file" : "files")}?";
            var lossNote = items.Count == 1 && untrackedFileCount == 0
                ? "Your edits in this file will be lost. This cannot be undone."
                : "Your edits in these files will be lost. This cannot be undone.";
            detailText = trashNote.Length > 0 ? $"{lossNote} {trashNote}" : lossNote;
            confirmText = "Discard";
            dangerous = true;
            if (discardCount > 1 || untrackedFileCount > 0)
            {
                listedItems = items.Select(item => item.Status == '?' ? $"{item.Path} (untracked)" : item.Path).ToList();
            }
        }

        var confirm = await new ConfirmDialog(
            title,
            question,
            detailText,
            confirmText,
            dangerous,
            listedItems).ShowDialog<bool>(this);
        if (confirm)
        {
            var tracked = items.Where(item => item.Status != '?').Select(item => item.Path).ToList();
            await RunQuietAsync(tab, "Discard", token => tab.DiscardChangesAsync(tracked, untrackedFiles, untrackedFolders, cancellationToken: token));
        }
    }

    private async void OnDiscardToolbarClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (tab.IsChangesView)
            {
                var selectedItems = GetSelectedChangeItems(tab);
                if (selectedItems.Count == 0 && tab.SelectedChange is { } selected)
                {
                    selectedItems.Add(selected);
                }

                if (selectedItems.Count > 0)
                {
                    await DiscardSelectedChangeAsync(tab, selectedItems);
                    return;
                }
            }

            if (tab.ChangesCount <= 0)
            {
                return;
            }

            var paths = DiscardTargets.ForAll(tab.StagedChanges.Concat(tab.UnstagedChanges));
            var confirm = await new ConfirmDialog(
                "Discard all changes",
                "Discard ALL changes in the working copy?",
                $"{tab.ChangesSummary}. Untracked files are kept. This cannot be undone.",
                "Discard all",
                dangerous: true).ShowDialog<bool>(this);
            if (confirm)
            {
                await RunProgressCommandAsync(tab, "Discard all", (output, token) => tab.DiscardAllChangesAsync(paths, output, token));
            }
        }, "Discard");
    }

    private async void OnDiscardHunkRequested(object? sender, HunkItem hunk)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab } || tab.CaptureShownDiff() is not { } shown)
            {
                return;
            }

            var confirm = await new ConfirmDialog(
                "Discard hunk",
                $"Discard changes in hunk {hunk.Index + 1}?",
                "Your edits in this hunk will be lost. This cannot be undone.",
                "Discard",
                dangerous: true).ShowDialog<bool>(this);
            if (confirm)
            {
                await RunShownDiffAsync(tab, "Discard hunk", "discarded", token => tab.DiscardHunkAsync(shown, hunk.Index, token));
            }
        }, "Discard hunk");
    }

    private void OnCommitOptionsOpening(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyout flyout
            || flyout.Items[^1] is not MenuItem recent
            || DataContext is not MainWindowViewModel { ActiveTab: { } tab } viewModel)
        {
            return;
        }

        var messages = viewModel.GetRepositorySettings(tab.RepoPath).RecentCommitMessages ?? [];
        recent.ItemsSource = messages.Count == 0
            ? new[] { new MenuItem { Header = "No recent commit messages", IsEnabled = false } }
            : (IEnumerable<MenuItem>)messages.Select(message =>
            {
                var subject = message.TrimStart().Split(['\r', '\n'], 2)[0];
                var characterOffsets = System.Globalization.StringInfo.ParseCombiningCharacters(subject);
                var label = characterOffsets.Length > 60 ? subject[..characterOffsets[60]] + "…" : subject;
                var item = new MenuItem { Header = label.Replace("_", "__", StringComparison.Ordinal) };
                ToolTip.SetTip(item, message);
                item.Click += async (_, _) => await RunUiAsync(async () =>
                {
                    if (!ReferenceEquals(viewModel.ActiveTab, tab))
                    {
                        return;
                    }

                    if (CommitMessageReplace.NeedsConfirmation(tab.CommitMessage, message))
                    {
                        var replace = await new ConfirmDialog(
                            "Recent commit message",
                            "Replace the current message?",
                            "The text in the message box is replaced by the recent message.",
                            "Replace",
                            dangerous: false).ShowDialog<bool>(this);
                        if (!replace || !ReferenceEquals(viewModel.ActiveTab, tab))
                        {
                            return;
                        }
                    }

                    tab.CommitMessage = message;
                }, "Recent commit message");
                return item;
            }).ToList();
    }

    private async void OnCommitClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel && tab.CanCommit)
            {
                var push = viewModel.PushAfterCommit && tab.HasUpstream;
                var error = await RunProgressCommandAsync(tab, "Committing", (output, token) => tab.CommitAsync(output, token));
                if (push && string.IsNullOrEmpty(error) && !tab.Progress.StopRequested)
                {
                    await PushAfterCommitAsync(viewModel, tab);
                }
            }
        }, "Commit");
    }

    private async Task PushAfterCommitAsync(MainWindowViewModel viewModel, RepoTabViewModel tab)
    {
        var upstream = tab.Upstream;
        var remotes = await tab.GetRemotesAsync();
        var remote = remotes
            .Select(item => item.Name)
            .Where(name => upstream.StartsWith(name + "/", StringComparison.Ordinal))
            .OrderByDescending(name => name.Length)
            .FirstOrDefault();
        if (remote is null)
        {
            return;
        }

        var options = new PushOptions(
            remote,
            tab.BranchName,
            ResolveRemoteBranch(upstream, remote, tab.BranchName),
            viewModel.PushTrack,
            viewModel.PushAllTags);
        await RunProgressCommandAsync(tab, "Pushing", (output, token) => tab.PushAsync(options, output, token), kind: ProgressKind.Network);
    }

    private void OnCommitMessageKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(PlatformModifier))
        {
            e.Handled = true;
            OnCommitClick(sender, e);
        }
    }

    private async void OnStageAllClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { CanRunCommands: true, ActiveTab: { } tab })
            {
                await RunQuietAsync(tab, "Stage all", token => tab.StageAllAsync(cancellationToken: token));
            }
        }, "Stage all");
    }

    private async void OnUnstageAllClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await RunQuietAsync(tab, "Unstage all", token => tab.UnstageAllAsync(cancellationToken: token));
            }
        }, "Unstage all");
    }
}
