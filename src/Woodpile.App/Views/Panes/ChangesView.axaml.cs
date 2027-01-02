using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Shell;

namespace Woodpile.App.Views;

/// <summary>The page with the changed files, the diff of the selected file and the commit message.</summary>
public sealed partial class ChangesView : Grid
{
    public ChangesView()
    {
        InitializeComponent();
        StagedChangesList.AddHandler(InputElement.KeyDownEvent, OnChangesListKeyDown, RoutingStrategies.Tunnel);
        UnstagedChangesList.AddHandler(InputElement.KeyDownEvent, OnChangesListKeyDown, RoutingStrategies.Tunnel);
        CommitMessageBox.AddHandler(InputElement.KeyDownEvent, OnCommitMessageKeyDown, RoutingStrategies.Tunnel);
        CommitTipHint.Text = Shortcuts.Format("Create the commit from the staged changes. Shortcut: Ctrl+Enter in the commit message box");
        ToolTip.SetTip(StageAllButton, "Stage all unstaged changes. Shortcut: Ctrl+Shift+S");
    }

    internal MainWindow Owner { get; set; } = null!;

    internal double ListWidth => ChangesGrid.ColumnDefinitions[0].ActualWidth;

    internal void ApplyListWidth(double width) =>
        ChangesGrid.ColumnDefinitions[0].Width = new GridLength(Math.Max(LayoutLimits.ChangesListMinWidth, width));

    internal void ClampColumns()
    {
        if (ChangesGrid.ColumnDefinitions.Count < 3)
        {
            return;
        }

        var columns = ChangesGrid.ColumnDefinitions;
        columns[0].MinWidth = LayoutLimits.ChangesListMinWidth;
        columns[2].MinWidth = LayoutLimits.ChangesDiffMinWidth;
        if (!columns[0].Width.IsAbsolute)
        {
            return;
        }

        var available = ChangesGrid.Bounds.Width;
        if (available <= 0)
        {
            return;
        }

        var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : LayoutLimits.SplitterSize;
        var maxList = Math.Max(
            LayoutLimits.ChangesListMinWidth,
            available - LayoutLimits.ChangesDiffMinWidth - splitter);
        var current = columns[0].Width.Value;
        var clamped = Math.Clamp(current, LayoutLimits.ChangesListMinWidth, maxList);
        if (Math.Abs(current - clamped) > 0.5)
        {
            columns[0].Width = new GridLength(clamped);
        }
    }

    internal void FocusCommitMessage() => CommitMessageBox.Focus(NavigationMethod.Tab);

    private void OnShowChangesClick(object? sender, RoutedEventArgs e) => Owner.OnShowChangesClick(sender, e);

    private void OnShowHistoryClick(object? sender, RoutedEventArgs e) => Owner.OnShowHistoryClick(sender, e);

    private void OnBlameClick(object? sender, RoutedEventArgs e) => Owner.OnBlameClick(sender, e);

    private void OnUpdateSubmodulesClick(object? sender, RoutedEventArgs e) => Owner.OnUpdateSubmodulesClick(sender, e);

    private void OnPushClick(object? sender, RoutedEventArgs e) => Owner.OnPushClick(sender, e);

    private void OnOpenExplorerClick(object? sender, RoutedEventArgs e) => Owner.OnOpenExplorerClick(sender, e);

    private void OnOpenTerminalClick(object? sender, RoutedEventArgs e) => Owner.OnOpenTerminalClick(sender, e);

    private void OnFileRowDoubleTapped(object? sender, TappedEventArgs e) => Owner.OnFileRowDoubleTapped(sender, e);

    private void OnWorkingDiffSelectionChanged(object? sender, EventArgs e)
    {
        if (sender is DiffViewControl view && DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.SetWorkingDiffSelection(view.SelectedLineIndexes);
        }
    }

    private void OnAmendLastCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.Amend = true;
            // The button is gone now. The message box shows after the next layout.
            Dispatcher.UIThread.Post(FocusCommitMessage, DispatcherPriority.Loaded);
        }
    }

    private async void OnStageSelectedChangeClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            // The button of the diff header. The pane can still show the file that was selected before.
            if (DataContext is not MainWindowViewModel { ActiveTab: { IsChangesDiffOutdated: false } tab })
            {
                return;
            }

            var items = ActionFiles(tab).Files;
            if (items.Count > 0)
            {
                await ToggleStageFilesAsync(tab, items);
            }
        }, "Update staging");
    }

    /// <returns>False when the user cancelled.</returns>
    internal async Task<bool> ToggleStageFilesAsync(RepoTabViewModel tab, IReadOnlyList<FileChangeItem> items)
    {
        if (items.Count == 0)
        {
            return false;
        }

        if (items[0].IsStaged)
        {
            var unstage = DiscardTargets.ForUnstage(items);
            var title = items.Count > 1 ? "Unstage files" : "Unstage file";
            await Owner.RunQuietAsync(tab, title, token => tab.UnstageFilesAsync(unstage, cancellationToken: token));
        }
        else if (await ConfirmStageConflictsAsync(tab, items))
        {
            var paths = items.Select(item => item.Path).ToList();
            var title = items.Count > 1 ? "Stage files" : "Stage file";
            await Owner.RunQuietAsync(tab, title, token => tab.StageFilesAsync(paths, cancellationToken: token));
        }
        else
        {
            return false;
        }

        return true;
    }

    /// <summary>A stage marks a conflict as resolved. So it asks first when the markers are still in a file.</summary>
    private async Task<bool> ConfirmStageConflictsAsync(RepoTabViewModel tab, IEnumerable<FileChangeItem> items)
    {
        var conflicted = items.Where(item => item.IsInConflict).Select(item => item.Path).ToList();
        if (conflicted.Count == 0)
        {
            return true;
        }

        var files = await tab.ReadFilesWithConflictMarkersAsync(conflicted);
        return files.Count == 0
            || await ConfirmConflictMarkersAsync(
                tab,
                files.Count == 1
                    ? $"\"{files[0]}\" still contains conflict markers. Stage it anyway?"
                    : $"{files.Count} files still contain conflict markers. Stage them anyway?",
                "Stage anyway",
                files.Count == 1 ? null : files);
    }

    private Task<bool> ConfirmConflictMarkersAsync(RepoTabViewModel tab, string question, string confirmText, IReadOnlyList<string>? files = null) =>
        AskKeepingRowFocusAsync(tab, new ConfirmDialog("Resolve conflict", question, null, confirmText, dangerous: true, files));

    private async void OnChangesListKeyDown(object? sender, KeyEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (e.KeyModifiers.HasFlag(Shortcuts.PlatformModifier)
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
                        await Owner.CopyTextAsync(string.Join(Environment.NewLine, paths));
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
                var (selected, fromFolder) = ActionFiles(tab, orFocused: true);
                if (selected.Count == 0)
                {
                    return;
                }

                e.Handled = true;
                await tab.DialogCommands.RunAsync(() => DiscardSelectedChangeAsync(tab, selected, fromFolder));
                return;
            }

            if (e.Key != Key.Space)
            {
                e.Handled = sender is ListBox treeList
                    && ChangeTree(tab, ReferenceEquals(treeList, StagedChangesList)) is { } tree
                    && Owner.HandleTreeKey(tree, e.Source, e.Key);
                return;
            }

            var items = ActionFiles(tab, orFocused: true).Files;
            if (items.Count == 0)
            {
                return;
            }

            e.Handled = true;
            await ToggleStageAndFocusNextAsync(tab, items);
        }, "Changes");
    }

    /// <param name="keepSelection">Moves only the focus, unless the selected file leaves its list too.</param>
    private async Task ToggleStageAndFocusNextAsync(
        RepoTabViewModel tab,
        IReadOnlyList<FileChangeItem> items,
        bool keepSelection = false)
    {
        if (items.Count == 0)
        {
            return;
        }

        var list = ChangesList(items[0].IsStaged);
        var nextKey = list.ItemsSource is TreeRowsSource<ITreeRow> rows ? NextChangeRow.KeyAfter(rows, items) : null;
        var select = !keepSelection || (tab.SelectedChange is { } selected && items.Contains(selected));
        var inputAtStart = Owner.UserInputCount;
        var isFocused = false;

        // The command also refreshes branches and submodules. The next Space must not wait for that.
        tab.StatusApplied += FocusWhenFilesLeft;
        try
        {
            if (!await ToggleStageFilesAsync(tab, items))
            {
                return;
            }
        }
        finally
        {
            tab.StatusApplied -= FocusWhenFilesLeft;
        }

        FocusWhenFilesLeft();

        void FocusWhenFilesLeft()
        {
            if (!isFocused && !NextChangeRow.HasAny(items[0].IsStaged ? tab.StagedChanges : tab.UnstagedChanges, items))
            {
                isFocused = true;
                Dispatcher.UIThread.Post(FocusNext);
            }
        }

        void FocusNext()
        {
            // The user went elsewhere: a jump back would send the next key to a file.
            if ((inputAtStart != Owner.UserInputCount && Owner.GetFocusedControl() is not null)
                || DataContext is not MainWindowViewModel viewModel
                || !ReferenceEquals(viewModel.ActiveTab, tab))
            {
                return;
            }

            list.UpdateLayout();
            if (!(list.IsEffectivelyVisible && FocusChangeItem(list, nextKey, select)) && CommitMessageBox.IsEffectivelyVisible)
            {
                FocusCommitMessage();
            }
        }
    }

    internal void FocusChangesList()
    {
        if (!FocusChangeItem(UnstagedChangesList) && !FocusChangeItem(StagedChangesList))
        {
            FocusCommitMessage();
        }
    }

    /// <param name="key">The row to focus. Without it or when it is gone, the first file gets the focus.</param>
    private static bool FocusChangeItem(ListBox list, string? key = null, bool select = true)
    {
        if (list.ItemsSource is not TreeRowsSource<ITreeRow> { Count: > 0 } rows || !list.IsEffectivelyVisible)
        {
            return false;
        }

        var index = key is null ? -1 : rows.IndexOfKey(key);
        if (index < 0)
        {
            // A file, so a repeated Space does not act on a whole folder. With all folders closed there is no file row.
            index = 0;
            while (index < rows.Count - 1 && rows.RowAt(index) is FileFolderRow)
            {
                index++;
            }

            if (rows.RowAt(index) is FileFolderRow)
            {
                index = 0;
            }
        }

        if (select)
        {
            list.SelectedIndex = index;
        }

        list.ScrollIntoView(index);
        list.UpdateLayout();
        // Rows are virtual: the first row control in the tree can belong to any file.
        var container = list.ContainerFromIndex(index);
        container?.Focus(NavigationMethod.Tab);
        return container is not null;
    }

    // The XAML uses this handler. The analyzer sees that only for EventArgs handlers, so it is not private.
    internal async void OnStageHunkRequested(object? _, HunkItem hunk)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab } && tab.CaptureShownDiff() is { } shown)
            {
                await RunShownDiffAsync(tab, "Apply hunk", AppliedVerb(shown), token => tab.ApplyHunkAsync(shown, hunk.Index, token));
            }
        }, "Apply hunk");
    }

    private async void OnApplySelectedLinesClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab } && tab.CanApplySelectedLines)
            {
                await ApplySelectedLinesAsync(tab);
            }
        }, "Apply selected lines");
    }

    private async void OnStageSelectedLinesRequested(object? sender, EventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab } viewModel || !tab.HasSelectedLines)
            {
                return;
            }

            if (tab.LineActionsBlockedReason is { } reason)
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
        await Owner.RunQuietAsync(tab, title, async token => done = await operation(token));
        if (!done && DataContext is MainWindowViewModel viewModel && ReferenceEquals(viewModel.ActiveTab, tab))
        {
            viewModel.StatusMessage = $"The file changed. Nothing was {verb}.";
        }
    }

    private async void OnDiscardSelectedLinesClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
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
                $"Discard {count} selected {noun} in '{shown.Change.Path}'? Woodpile keeps a backup in Actions > Backups.",
                count == 1 ? "Your edits in this line will be reverted." : "Your edits in these lines will be reverted.",
                "Discard",
                dangerous: true).ShowDialog<bool>(Owner);
            if (confirm)
            {
                await RunShownDiffAsync(tab, "Discard selected lines", "discarded", token => tab.DiscardSelectedLinesAsync(shown, token));
            }
        }, "Discard selected lines");
    }

    private async void OnDiscardChangeClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunDialogCommandAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { IsChangesDiffOutdated: false } tab })
            {
                return;
            }

            var (items, fromFolder) = ActionFiles(tab);
            if (items.Count > 0)
            {
                await DiscardSelectedChangeAsync(tab, items, fromFolder);
            }
        }, "Discard");
    }

    /// <param name="fromFolder">A folder row gave the files.</param>
    internal async Task DiscardSelectedChangeAsync(RepoTabViewModel tab, IReadOnlyList<FileChangeItem> items, bool fromFolder = false)
    {
        if (items.Count == 0)
        {
            return;
        }

        if (items.Any(item => item.IsStaged))
        {
            await Owner.ShowTabDialogAsync(tab, new ErrorDialog("Discard", "Unstage staged files before discarding them."));
            return;
        }

        if (DisabledActionRules.DiscardBlockedReason(false, anyFileInConflict: items.Any(item => item.IsInConflict)) is { } blocked)
        {
            await Owner.ShowTabDialogAsync(tab, new ErrorDialog("Discard", blocked));
            return;
        }

        var selection = await DiscardTargets.ForSelectionAsync(items, folder => tab.Session.ReadUntrackedFilesAsync(folder), fromFolder);
        // The listing can be older than the disk. Only the count in the question checks what still exists.
        if (DiscardQuestion.For(items, selection, PlatformShell.TrashName, path => File.Exists(Path.Combine(tab.RepoPath, path)) || Directory.Exists(Path.Combine(tab.RepoPath, path))) is not { } question)
        {
            var message = selection.Repositories.Count > 0
                ? $"Nothing to discard. Not touched: {string.Join(", ", selection.Repositories)} (a git repository)."
                : "Nothing to discard. The selected files are no longer on disk.";
            await Owner.ShowTabDialogAsync(tab, new ErrorDialog("Discard", message));
            return;
        }

        var shown = await tab.ReadStampsAsync(selection, items);
        var notice = await tab.ReadDiscardNoticeAsync(items);
        var confirm = await AskKeepingRowFocusAsync(tab, new ConfirmDialog(
            question.Title,
            question.Question,
            DiscardQuestion.WithHiddenChanges(question.Detail, tab.DiffWhitespace, selection.Tracked.Count),
            question.ConfirmText,
            dangerous: true,
            question.Items,
            notice: notice));
        if (confirm)
        {
            await Owner.RunQuietAsync(tab, "Discard", token => tab.DiscardChangesAsync(selection, shown, cancellationToken: token));
        }
    }

    // Not private for the same reason as OnStageHunkRequested.
    internal async void OnDiscardHunkRequested(object? _, HunkItem hunk)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab } || tab.CaptureShownDiff() is not { } shown)
            {
                return;
            }

            var confirm = await new ConfirmDialog(
                "Discard hunk",
                $"Discard changes in hunk {hunk.Index + 1}?",
                "Your edits in this hunk will be reverted. Woodpile keeps a backup in Actions > Backups.",
                "Discard",
                dangerous: true).ShowDialog<bool>(Owner);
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
                item.Click += async (_, _) => await Owner.RunUiAsync(async () =>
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
                            dangerous: true).ShowDialog<bool>(Owner);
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
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel && await viewModel.Commits.RunAsync(tab))
            {
                await Owner.RunUiAsync(() => viewModel.Push.RunAfterCommitAsync(tab), "Push");
            }
        }, "Commit");
    }

    private void OnCommitMessageKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(Shortcuts.PlatformModifier))
        {
            e.Handled = true;
            OnCommitClick(sender, e);
        }
    }

    internal async void OnStageAllClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { CanRunCommands: true, ActiveTab: { } tab }
                && await ConfirmStageConflictsAsync(tab, tab.UnstagedChanges))
            {
                await Owner.RunQuietAsync(tab, "Stage all", token => tab.StageAllAsync(cancellationToken: token));
            }
        }, "Stage all");
    }

    private async void OnUnstageAllClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await Owner.RunQuietAsync(tab, "Unstage all", token => tab.UnstageAllAsync(cancellationToken: token));
            }
        }, "Unstage all");
    }
}
