using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private static void ApplyPlatformMenuGestures(ItemCollection items)
    {
        foreach (var item in items.OfType<MenuItem>())
        {
            if (item.InputGesture is { } gesture && gesture.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                item.InputGesture = new KeyGesture(
                    gesture.Key,
                    (gesture.KeyModifiers & ~KeyModifiers.Control) | KeyModifiers.Meta);
            }

            ApplyPlatformMenuGestures(item.Items);
        }
    }

    private void ApplyPlatformTips()
    {
        foreach (var control in this.GetLogicalDescendants().OfType<Control>())
        {
            if (ToolTip.GetTip(control) is string tip)
            {
                ToolTip.SetTip(control, Shortcuts.Format(tip));
            }
        }
    }

    private void OnCommitFileContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control anchor
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || tab.IsCommitFilesStale)
        {
            return;
        }

        var row = FindContextItem(e.Source, tab.SelectedCommitRows.FirstOrDefault());
        if (row is null)
        {
            return;
        }

        e.Handled = true;
        if (!tab.SelectedCommitRows.Contains(row))
        {
            tab.SelectCommitRows([row]);
        }

        if (tab.SelectedCommitRows is [CommitFileRow { File: var file }])
        {
            ShowFileContextMenu(anchor, tab, file.Path, viewModel, comparison: tab.IsComparingCommits, commitFile: file);
        }
        else
        {
            ShowMultiCommitFileContextMenu(anchor, tab, tab.SelectedCommitFiles, row as FileFolderRow, viewModel);
        }
    }

    private void OnChangeFileContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control anchor
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        var file = FindContextItem(e.Source, tab.SelectedChange);
        if (file is null)
        {
            return;
        }

        e.Handled = true;
        var selected = tab.SelectedChanges;
        if (selected.Count == 0 || !selected.Contains(file))
        {
            SelectSingleChangeItem(tab, file);
            selected = [file];
        }

        if (selected.Count > 1)
        {
            ShowMultiChangeContextMenu(anchor, tab, selected);
        }
        else
        {
            ShowFileContextMenu(anchor, tab, file.Path, viewModel, file);
        }
    }

    private void SelectSingleChangeItem(RepoTabViewModel tab, FileChangeItem file)
    {
        StagedChangesList.UnselectAll();
        UnstagedChangesList.UnselectAll();
        var list = file.IsStaged ? StagedChangesList : UnstagedChangesList;
        var target = list.Items.OfType<FileChangeItem>()
            .FirstOrDefault(item => item.IsStaged == file.IsStaged && string.Equals(item.Path, file.Path, StringComparison.Ordinal))
            ?? file;
        list.SelectedItem = target;
        tab.SetSelectedChanges([target], target);
    }

    private void OnCommitMessageContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not SelectableTextBlock text
            || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
        {
            return;
        }

        e.Handled = true;
        var flyout = new MenuFlyout();
        var copy = new MenuItem { Header = "Copy", IsEnabled = text.CanCopy };
        copy.Click += (_, _) => text.Copy();
        flyout.Items.Add(copy);
        var message = tab.CommitFullMessage;
        var copyMessage = new MenuItem { Header = "Copy message", IsEnabled = message.Length > 0 };
        copyMessage.Click += async (_, _) => await RunUiAsync(() => CopyTextAsync(message), "Copy message");
        flyout.Items.Add(copyMessage);
        flyout.ShowAt(text, showAtPointer: true);
    }

    private void ShowMultiCommitFileContextMenu(
        Control anchor,
        RepoTabViewModel tab,
        IReadOnlyList<CommitFileItem> files,
        FileFolderRow? folder,
        MainWindowViewModel viewModel)
    {
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true)
        {
            var menuItem = new MenuItem { Header = header, IsEnabled = isEnabled };
            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        flyout.Items.Add(new MenuItem { Header = "File history", IsEnabled = false });
        var openEditorLabel = PlatformText.OpenInEditor(viewModel.EditorCommand);
        var openBlocked = DisabledActionRules.OpenFilesBlockedReason(files.Count);
        AddAction(
            openEditorLabel,
            () => RunShellActionAsync(openEditorLabel, () =>
            {
                foreach (var file in files)
                {
                    _platformShell.OpenInEditor(viewModel.EditorCommand, ToRepoFullPath(tab, file.Path));
                }
            }),
            openBlocked is null);
        SetDisabledHint(flyout, openBlocked);
        AddAction(
            "Copy paths",
            () => CopyTextAsync(string.Join(Environment.NewLine, files.Select(file => file.Path))));
        if (folder is not null)
        {
            ShowCommitFolderItems(flyout, tab, folder);
        }

        flyout.ShowAt(anchor, showAtPointer: true);
    }

    private void ShowMultiChangeContextMenu(
        Control anchor,
        RepoTabViewModel tab,
        IReadOnlyList<FileChangeItem> items)
    {
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true)
        {
            var menuItem = new MenuItem { Header = header, IsEnabled = isEnabled };
            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        AddAction(items.All(item => item.IsStaged) ? "Unstage" : "Stage", () => ToggleStageFilesAsync(tab, items));
        var discardBlocked = DisabledActionRules.DiscardBlockedReason(items.Any(item => item.IsStaged));
        var discardHeader = items.All(item => item.Status == '?')
            ? $"Delete {items.Count} files\u2026"
            : $"Discard {items.Count} files\u2026";
        AddAction(discardHeader, () => DiscardSelectedChangeAsync(tab, items), isEnabled: discardBlocked is null);
        SetDisabledHint(flyout, discardBlocked);

        AddAction(
            "Copy paths",
            () => CopyTextAsync(string.Join(Environment.NewLine, items.Select(item => item.Path))));
        flyout.ShowAt(anchor, showAtPointer: true);
    }

    private async void OnFileRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Visual source
            || source.FindAncestorOfType<CheckBox>(includeSelf: true) is not null
            || DataContext is not MainWindowViewModel { ActiveTab: { } tab } viewModel)
        {
            return;
        }

        var row = source.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (row?.DataContext is FileFolderRow folder)
        {
            // Two fast clicks on the chevron are two toggles. They must not add a third one here.
            if (source.FindAncestorOfType<Button>(includeSelf: true) is null && !tab.IsCommitFilesStale)
            {
                ToggleCommitFolder(tab, folder, !folder.IsExpanded);
            }

            return;
        }

        var (path, isDeleted) = row?.DataContext switch
        {
            FileChangeItem change => (change.Path, change.IsDeleted),
            CommitFileRow { File: var file } => (file.Path, file.IsDeleted),
            _ => (null, false),
        };
        if (path is null || isDeleted || path.EndsWith('/') || path.EndsWith('\\'))
        {
            return;
        }

        var fullPath = ToRepoFullPath(tab, path);
        await RunShellActionAsync(
            PlatformText.OpenInEditor(viewModel.EditorCommand),
            () => _platformShell.OpenInEditor(viewModel.EditorCommand, fullPath));
    }

    private static string ToRepoFullPath(RepoTabViewModel tab, string path) =>
        Path.Combine(
            tab.RepoPath,
            path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    private static T? FindContextItem<T>(object? source, T? fallback) where T : class
    {
        if (source is Visual visual)
        {
            for (var current = visual; current is not null; current = current.GetVisualParent())
            {
                if (current.DataContext is T item)
                {
                    return item;
                }
            }
        }

        return fallback;
    }

    private void ShowFileContextMenu(
        Control anchor,
        RepoTabViewModel tab,
        string path,
        MainWindowViewModel viewModel,
        FileChangeItem? change = null,
        bool comparison = false,
        CommitFileItem? commitFile = null)
    {
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true)
        {
            var menuItem = new MenuItem { Header = header, IsEnabled = isEnabled };
            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        var fullPath = ToRepoFullPath(tab, path);
        AddAction("File history", () => tab.OpenFileHistoryAsync(path));
        AddBlameMenuItem(flyout, tab, change, commitFile, comparison);
        AddExternalDiffMenuItem(flyout, tab, change, commitFile);
        var openEditorLabel = PlatformText.OpenInEditor(viewModel.EditorCommand);
        AddAction(openEditorLabel, () => RunShellActionAsync(openEditorLabel, () => _platformShell.OpenInEditor(viewModel.EditorCommand, fullPath)));
        if (!comparison)
        {
            AddAction(PlatformText.ShowInFolder, () => RunShellActionAsync(PlatformText.ShowInFolder, () =>
            {
                var folder = Directory.Exists(fullPath)
                    ? fullPath
                    : Path.GetDirectoryName(fullPath) ?? tab.RepoPath;
                _platformShell.OpenFolder(folder);
            }));
        }
        AddAction("Copy path", () => CopyTextAsync(path));
        if (change is not null)
        {
            var discardBlocked = DisabledActionRules.DiscardBlockedReason(change.IsStaged, singleFile: true);
            AddAction(
                change.Status == '?' ? "Delete" : "Discard changes...",
                () => DiscardSelectedChangeAsync(tab, [change]),
                isEnabled: discardBlocked is null);
            SetDisabledHint(flyout, discardBlocked);
        }

        flyout.ShowAt(anchor, showAtPointer: true);
    }

    private void AddExternalDiffMenuItem(
        MenuFlyout flyout,
        RepoTabViewModel tab,
        FileChangeItem? change,
        CommitFileItem? commitFile)
    {
        var request = change is not null
            ? RepoTabViewModel.ExternalDiffRequestFor(change)
            : commitFile is not null ? tab.ExternalDiffRequestFor(commitFile) : null;
        var menuItem = new MenuItem
        {
            Header = "External diff",
            InputGesture = new KeyGesture(Key.D, Shortcuts.PlatformModifier),
            IsEnabled = request is not null,
        };
        if (request is not null)
        {
            menuItem.Click += async (_, _) => await RunUiAsync(() => OpenExternalDiffAsync(tab, request), "External diff");
        }

        flyout.Items.Add(menuItem);
    }

    private async void OnBranchContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not Button { DataContext: BranchItem branch } button
                || string.IsNullOrEmpty(branch.Name)
                || DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            e.Handled = true;
            await ShowBranchContextMenuAsync(button, branch, viewModel, tab, showAtPointer: true);
        }, "Branch actions");
    }

    private async Task ShowBranchContextMenuAsync(
        Control anchor,
        BranchItem branch,
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        IReadOnlyList<RefInfo> refs;
        try
        {
            refs = await tab.Session.ReadRefsAsync();
        }
        catch (GitException)
        {
            refs = [];
        }

        var remotes = await tab.GetRemotesAsync();
        var currentBranch = tab.BranchName;
        var hasUpstream = !string.IsNullOrWhiteSpace(branch.Upstream);
        var upstream = branch.Upstream ?? string.Empty;
        var remote = string.Empty;
        var remoteBranch = string.Empty;
        var hasRemoteParts = hasUpstream && TrySplitUpstream(upstream, out remote, out remoteBranch);
        var flyout = new MenuFlyout();

        void AddAction(
            string header,
            Func<Task> action,
            bool isEnabled = true,
            IBrush? foreground = null,
            KeyGesture? gesture = null)
        {
            var item = new MenuItem { Header = header, IsEnabled = isEnabled };
            if (foreground is not null)
            {
                item.Foreground = foreground;
            }

            if (gesture is not null)
            {
                item.InputGesture = gesture;
            }

            item.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(item);
        }

        void AddCommand(
            string header,
            Func<Action<string>, CancellationToken, Task<string?>> action,
            bool isEnabled = true,
            string? title = null,
            KeyGesture? gesture = null,
            ProgressKind kind = ProgressKind.Local)
        {
            var item = new MenuItem { Header = header, IsEnabled = isEnabled };
            if (gesture is not null)
            {
                item.InputGesture = gesture;
            }

            item.Click += async (_, _) => await RunUiAsync(() => RunProgressCommandAsync(tab, title ?? header, action, kind: kind), title ?? header);
            flyout.Items.Add(item);
        }

        MenuItem AddSubmenu(string header, bool isEnabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = isEnabled };
            flyout.Items.Add(item);
            return item;
        }

        void AddChildAction(MenuItem parent, string header, Func<Task> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await RunUiAsync(action, header);
            parent.Items.Add(item);
        }

        void AddChildCommand(
            MenuItem parent,
            string header,
            Func<Action<string>, CancellationToken, Task<string?>> action,
            ProgressKind kind = ProgressKind.Local)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await RunUiAsync(() => RunProgressCommandAsync(tab, header, action, kind: kind), header);
            parent.Items.Add(item);
        }

        flyout.Items.Add(new MenuItem
        {
            Header = new TextBlock
            {
                Text = branch.Name,
                FontFamily = UiTokens.MonoFontFamily,
            },
            IsEnabled = false,
        });
        flyout.Items.Add(new Separator());

        AddCommand(
            "Checkout",
            (_, token) => viewModel.CheckoutBranchAsync(tab, branch.Name, token),
            isEnabled: !branch.IsCurrent);
        AddAction(
            $"Merge into {currentBranch}...",
            () => ConfirmAndMergeBranchAsync(tab, branch.Name),
            isEnabled: !branch.IsCurrent);
        AddAction(
            $"Rebase {currentBranch} onto this branch...",
            () => ConfirmAndRebaseBranchAsync(tab, currentBranch, branch.Name, branch.Name),
            isEnabled: !branch.IsCurrent);
        flyout.Items.Add(new Separator());

        AddCommand(
            hasUpstream ? $"Pull {upstream}" : "Pull",
            (output, token) => tab.PullAsync(ResolvePullStrategy(viewModel, tab), output, token),
            isEnabled: branch.IsCurrent && hasUpstream,
            title: "Pull",
            kind: ResolvePullStrategy(viewModel, tab) == PullStrategy.Rebase ? ProgressKind.Rewrite : ProgressKind.Local);
        AddCommand(
            hasUpstream ? $"Fast-forward to {upstream}" : "Fast-forward",
            (output, token) => hasRemoteParts
                ? tab.FastForwardBranchAsync(remote, remoteBranch, branch.Name, output, token)
                : Task.FromResult<string?>(null),
            isEnabled: !branch.IsCurrent && hasRemoteParts && branch.Behind > 0 && branch.Ahead == 0,
            title: "Fast-forward",
            kind: ProgressKind.Network);
        AddCommand(
            hasUpstream ? $"Push to {upstream}" : "Push",
            (output, token) => hasRemoteParts
                ? tab.PushAsync(new PushOptions(remote, branch.Name, remoteBranch, Track: true), output, token)
                : Task.FromResult<string?>(null),
            isEnabled: hasRemoteParts,
            title: "Push",
            kind: ProgressKind.Network);

        var pushToItem = AddSubmenu("Push to...", isEnabled: remotes.Count > 0);
        foreach (var remoteItem in remotes)
        {
            var selectedRemote = remoteItem.Name;
            AddChildAction(
                pushToItem,
                selectedRemote,
                () => ShowPushDialogAsync(viewModel, tab, branch.Name, selectedRemote));
        }

        if (remotes.Count == 0)
        {
            pushToItem.Items.Add(new MenuItem { Header = "No remotes", IsEnabled = false });
        }

        var trackItem = AddSubmenu("Track remote branch");
        foreach (var reference in refs
                     .Where(reference => reference.Kind == RefKind.RemoteBranch
                         && !reference.Name.EndsWith("/HEAD", StringComparison.Ordinal)
                         && string.Equals(GetShortRemoteBranchName(reference.Name), branch.Name, StringComparison.Ordinal))
                     .OrderBy(reference => reference.Name, StringComparer.OrdinalIgnoreCase))
        {
            var upstreamName = reference.Name;
            AddChildCommand(
                trackItem,
                upstreamName,
                (output, token) => tab.TrackBranchAsync(branch.Name, upstreamName, output, token));
        }

        AddChildAction(trackItem, "Other...", () => TrackBranchFromPromptAsync(tab, branch, remotes));
        if (hasUpstream)
        {
            trackItem.Items.Add(new Separator());
            AddChildCommand(
                trackItem,
                "Stop tracking",
                (output, token) => tab.UntrackBranchAsync(branch.Name, output, token));
        }

        flyout.Items.Add(new Separator());

        AddAction(
            $"Compare with {currentBranch}",
            () => ShowBranchDiffAsync(
                tab,
                tab.BranchName == "detached HEAD" ? "HEAD" : tab.BranchName,
                branch.Name,
                "Compare branches",
                "Compare branches"),
            isEnabled: !branch.IsCurrent);
        AddAction(
            "New branch from here...",
            () => OpenCreateBranchDialogAsync(viewModel, tab, branch.Name));
        AddAction(
            "New worktree...",
            () => OpenCreateWorktreeDialogAsync(viewModel, tab, null, branch.Name));
        flyout.Items.Add(new Separator());

        var prIsBaseBranch = PullRequestBranchRule.IsBaseBranch(
            branch.Name,
            ResolveBaseBranchName(viewModel, tab));
        AddAction(
            "Create pull request...",
            () => CreatePullRequestAsync(viewModel, tab, remote, branch.Name),
            isEnabled: hasRemoteParts && !prIsBaseBranch);
        if (prIsBaseBranch && flyout.Items[^1] is MenuItem prItem)
        {
            ToolTip.SetShowOnDisabled(prItem, true);
            ToolTip.SetTip(prItem, PullRequestBranchRule.BaseBranchHint(branch.Name));
        }

        AddAction("Copy branch name", () => CopyTextAsync(branch.Name));
        flyout.Items.Add(new Separator());

        AddAction(
            "Rename...",
            () => RenameBranchWithPromptAsync(tab, branch),
            gesture: new KeyGesture(Key.F2));
        AddAction(
            "Delete...",
            () => DeleteBranchWithConfirmationAsync(tab, branch),
            isEnabled: !branch.IsCurrent,
            foreground: LookupBrush("WpDangerBrush"),
            gesture: new KeyGesture(Key.Delete));
        SetDisabledHint(flyout, DisabledActionRules.DeleteBranchBlockedReason(branch.IsCurrent));

        flyout.ShowAt(anchor, showAtPointer: showAtPointer);
    }

    private static void SetDisabledHint(MenuFlyout flyout, string? reason) =>
        SetDisabledHint(flyout.Items[^1] as MenuItem, reason);

    private static void SetDisabledHint(MenuItem? item, string? reason)
    {
        if (item is null || reason is null)
        {
            return;
        }

        ToolTip.SetShowOnDisabled(item, true);
        ToolTip.SetTip(item, reason);
    }

    private async void OnHistoryContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || sender is not Control control)
            {
                return;
            }

            var commit = FindContextItem<HistoryRow>(e.Source, tab.SelectedCommit);
            if (commit is null)
            {
                return;
            }

            e.Handled = true;
            await ShowHistoryContextMenuAsync(control, commit, viewModel, tab, showAtPointer: true);
        }, "Commit actions");
    }

    private async Task ShowHistoryContextMenuAsync(
        Control control,
        HistoryRow commit,
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        var eligibility = tab.GetCachedRewriteEligibility(commit);
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = isEnabled };
            item.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(item);
        }

        MenuItem AddSubmenu(string header)
        {
            var item = new MenuItem { Header = header };
            flyout.Items.Add(item);
            return item;
        }

        void AddChildAction(MenuItem parent, string header, Func<Task> action, bool isEnabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = isEnabled };
            item.Click += async (_, _) => await RunUiAsync(action, header);
            parent.Items.Add(item);
        }

        AddAction("Copy SHA", () => CopyTextAsync(commit.Sha));
        AddAction("Create branch...",
            () => OpenCreateBranchDialogAsync(viewModel, tab, commit.Sha, $"{commit.ShortSha} ({commit.Subject})"));
        AddAction("Create tag...", () => OpenCreateTagDialogAsync(viewModel, tab, commit.Sha, commit.ShortSha, commit.Subject));
        AddAction("Create worktree...", () => OpenCreateWorktreeDialogAsync(viewModel, tab, commit.Sha, null));
        AddAction("Checkout detached", async () =>
        {
            var ok = await new ConfirmDialog(
                "Checkout detached",
                $"Switch to detached HEAD at {commit.ShortSha}?",
                null,
                "Checkout",
                dangerous: false).ShowDialog<bool>(this);
            if (!ok)
            {
                return;
            }

            await RunProgressCommandAsync(
                tab,
                "Checkout detached",
                (output, token) => tab.CheckoutDetachedAsync(commit.Sha, output, token));
        }, isEnabled: !commit.IsHead);
        AddAction("Merge into current…",
            () => ConfirmAndMergeBranchAsync(tab, commit.Sha, $"{commit.ShortSha} ({commit.Subject})"),
            isEnabled: !commit.IsHead);
        AddAction("Cherry-pick", async () =>
        {
            var ok = await new ConfirmDialog(
                "Cherry-pick",
                $"Cherry-pick {commit.ShortSha} ({commit.Subject}) onto {tab.BranchName}?",
                null,
                "Cherry-pick",
                dangerous: false).ShowDialog<bool>(this);
            if (!ok)
            {
                return;
            }

            await RunProgressCommandAsync(tab, "Cherry-pick", (output, token) => tab.CherryPickAsync(commit.Sha, output, token));
        }, isEnabled: !commit.IsHead);
        AddAction("Revert", async () =>
        {
            var ok = await new ConfirmDialog(
                "Revert",
                $"Revert commit {commit.ShortSha} ({commit.Subject})?",
                null,
                "Revert",
                dangerous: false).ShowDialog<bool>(this);
            if (!ok)
            {
                return;
            }

            await RunProgressCommandAsync(tab, "Revert", (output, token) => tab.RevertAsync(commit.Sha, output, token));
        });
        var commitLabel = $"{commit.ShortSha} ({commit.Subject})";
        AddAction("Reset soft", () => ConfirmAndResetAsync(tab, commit.Sha, commit.ShortSha, commitLabel, ResetMode.Soft, "Changes stay staged."));
        AddAction("Reset mixed", () => ConfirmAndResetAsync(tab, commit.Sha, commit.ShortSha, commitLabel, ResetMode.Mixed, "Changes stay in the working tree."));
        AddAction("Reset hard...", () => ConfirmAndResetAsync(tab, commit.Sha, commit.ShortSha, commitLabel, ResetMode.Hard, "Changes are discarded."));
        if (eligibility is null or { CanRewrite: true })
        {
            var rewriteBlocked = DisabledActionRules.RewriteBlockedReason(tab.HasOperationBanner);
            var rewriteAllowed = rewriteBlocked is null;
            var editHistory = AddSubmenu("Edit history");
            AddChildAction(editHistory, "Reword...", () => RewordCommitAsync(viewModel, tab, commit), rewriteAllowed);
            AddChildAction(
                editHistory,
                "Fixup into previous",
                () => FixupCommitAsync(viewModel, tab, commit),
                isEnabled: rewriteAllowed && eligibility is not { IsRoot: true });
            AddChildAction(editHistory, "Drop...", () => DropCommitAsync(viewModel, tab, commit), rewriteAllowed);
            foreach (var editItem in editHistory.Items.OfType<MenuItem>())
            {
                SetDisabledHint(editItem, rewriteBlocked);
            }

            if (rewriteAllowed && eligibility is { IsRoot: true })
            {
                SetDisabledHint(editHistory.Items.OfType<MenuItem>().ElementAt(1), DisabledActionRules.FixupRootCommitHint);
            }
        }

        AddAction("Backups...", () => OpenHistoryEditsAsync(viewModel, tab));
        flyout.ShowAt(control, showAtPointer: showAtPointer);
    }

    private async Task ConfirmAndResetAsync(
        RepoTabViewModel tab,
        string targetRev,
        string shortName,
        string displayName,
        ResetMode mode,
        string detail)
    {
        var label = mode switch
        {
            ResetMode.Soft => "Reset soft",
            ResetMode.Mixed => "Reset mixed",
            _ => "Reset hard",
        };
        var branchPushed = false;
        try
        {
            branchPushed = await new CommitOps(tab.Session.Runner).IsHeadOnRemoteAsync(tab.RepoPath);
        }
        catch (GitException)
        {
        }

        List<string>? lostFiles = null;
        string question;
        string detailText;
        if (mode == ResetMode.Hard)
        {
            question = $"Reset current branch and discard changes to {shortName}?";
            try
            {
                var status = await tab.Session.ReadStatusAsync();
                lostFiles = status.Changes
                    .Where(change => change.Status != FileChangeStatus.Untracked)
                    .Select(change => change.Path)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
            }
            catch (GitException)
            {
            }

            detailText = lostFiles is { Count: > 0 }
                ? "Files that will be lost are listed below. A backup ref is created first."
                : "A backup ref is created first.";
        }
        else
        {
            question = $"Move {tab.BranchName} to {displayName}?";
            detailText = $"{detail} A backup ref is created first.";
        }

        if (branchPushed)
        {
            detailText += " The branch is already pushed. You will need a force push.";
        }

        var ok = await new ConfirmDialog(
            label,
            question,
            detailText,
            "Reset",
            mode == ResetMode.Hard,
            lostFiles is { Count: > 0 } ? lostFiles : null).ShowDialog<bool>(this);
        if (!ok)
        {
            return;
        }

        await RunProgressCommandAsync(
            tab,
            label,
            (output, token) => tab.ResetAsync(targetRev, mode, output, token));
    }
}
