using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Shell;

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

    internal void OnCommitFileContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control anchor
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || tab.CommitDetails.IsCommitFilesStale)
        {
            return;
        }

        var row = FindContextItem(e.Source, tab.CommitDetails.SelectedCommitRows.FirstOrDefault());
        if (row is null)
        {
            return;
        }

        e.Handled = true;
        if (!tab.CommitDetails.SelectedCommitRows.Contains(row))
        {
            tab.CommitDetails.SelectCommitRows([row]);
        }

        if (tab.CommitDetails.SelectedCommitRows is [CommitFileRow { File: var file }])
        {
            ShowFileContextMenu(anchor, tab, file.Path, viewModel, comparison: tab.CommitDetails.IsComparingCommits, commitFile: file);
        }
        else
        {
            ShowMultiCommitFileContextMenu(anchor, tab, tab.CommitDetails.SelectedCommitFiles, row as FileFolderRow, viewModel);
        }
    }

    internal void OnCommitMessageContextRequested(object? sender, ContextRequestedEventArgs e)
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
        var message = tab.CommitDetails.CommitFullMessage;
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

        var history = new MenuItem { Header = "File history", IsEnabled = false };
        SetDisabledHint(history, "Select one file to see its history.");
        flyout.Items.Add(history);
        flyout.Items.Add(new Separator());
        var openEditorLabel = PlatformText.OpenInEditor(viewModel.EditorCommand);
        var commitSha = tab.CommitDetails.IsComparingCommits ? string.Empty : tab.CommitDetails.SelectedCommit?.Sha ?? string.Empty;
        var snapshots = files
            .Select(file => new RepositoryFileSnapshot(
                tab.RepoPath, commitSha, file.BlobOid ?? string.Empty, file.Path, null, file.Kind, Mode: file.Mode))
            .ToArray();
        var headSha = tab.CurrentHeadSha();
        var openBlocked = DisabledActionRules.OpenFilesBlockedReason(files.Count);
        if (openBlocked is null)
        {
            foreach (var snapshot in snapshots)
            {
                var check = RepositoryPathSafety.CheckWorkingFile(tab.RepoPath, snapshot.Path);
                openBlocked = DisabledActionRules.OpenInEditorBlockedReason(snapshot, headSha, check);
                if (openBlocked is not null)
                {
                    break;
                }
            }
        }

        AddAction(
            openEditorLabel,
            async () =>
            {
                foreach (var snapshot in snapshots)
                {
                    await viewModel.FileActions.OpenInEditorAsync(
                        tab.Session, viewModel.EditorCommand, snapshot, tab.LifetimeToken);
                }
            },
            openBlocked is null);
        if (flyout.Items[^1] is MenuItem editorItem)
        {
            var editorName = PlatformText.EditorName(viewModel.EditorCommand);
            var editorTarget = editorName.Length > 0 ? editorName : "the editor";
            ToolTip.SetTip(
                editorItem,
                openBlocked ?? $"Open the working files in {editorTarget}, not the version at the selected commit. They may include uncommitted changes.");
            if (openBlocked is not null)
            {
                ToolTip.SetShowOnDisabled(editorItem, true);
            }
        }

        flyout.Items.Add(new Separator());
        AddAction(
            "Copy paths",
            () => CopyTextAsync(string.Join(Environment.NewLine, files.Select(file => file.Path))));
        if (folder is not null && CommitTree(tab) is { } tree)
        {
            AddFolderItems(flyout, tree, folder);
        }

        flyout.ShowAt(anchor, showAtPointer: true);
    }

    internal void ShowMultiChangeContextMenu(
        Control anchor,
        RepoTabViewModel tab,
        IReadOnlyList<FileChangeItem> items,
        FileFolderRow? folder)
    {
        var flyout = new MenuFlyout();
        var menu = new MenuBuilder(flyout, RunUiAsync);
        menu.Item(items.All(item => item.IsStaged) ? "Unstage" : "Stage", () => ChangesOverlay.ToggleStageFilesAsync(tab, items));
        menu.Separator();
        menu.Item(
            "Copy paths",
            () => CopyTextAsync(string.Join(Environment.NewLine, items.Select(item => item.Path))));
        if (folder is not null && ChangesOverlay.ChangeTree(tab, folder.IsStaged == true) is { } tree)
        {
            AddFolderItems(flyout, tree, folder);
        }

        flyout.Items.Add(new Separator());
        var discardBlocked = DisabledActionRules.DiscardBlockedReason(
            items.Any(item => item.IsStaged), anyFileInConflict: items.Any(item => item.IsInConflict));
        var touched = DiscardTargets.CountTouched(items, path => Path.Exists(Path.Combine(ToRepoFullPath(tab, path), ".git")));
        var count = touched == 1 ? "1 file" : $"{touched} files";
        var discardHeader = items.All(item => item.IsNewOnDisk)
            ? $"Delete {count}\u2026"
            : $"Discard {count}\u2026";
        var fromFolder = tab.SelectedChangeRows.OfType<FileFolderRow>().Any();
        menu.Item(
            discardHeader,
            () => ChangesOverlay.DiscardSelectedChangeAsync(tab, items, fromFolder),
            isEnabled: discardBlocked is null,
            disabledTip: discardBlocked,
            foreground: LookupBrush("WpDangerBrush"));

        flyout.ShowAt(anchor, showAtPointer: true);
    }

    internal async void OnFileRowDoubleTapped(object? sender, TappedEventArgs e)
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
            if (!TreeChevron.IsSourceOf(e) && TreeOf(tab, folder) is { } tree)
            {
                ToggleFolder(tree, folder, !folder.IsExpanded);
            }

            return;
        }

        string? path;
        var isDeleted = false;
        RepositoryFileSnapshot snapshot;
        switch (row?.DataContext)
        {
            case ChangeFileRow { File: var change }:
                path = change.Path;
                isDeleted = change.IsDeleted;
                snapshot = RepositoryFileSnapshot.WorkingCopy(tab.RepoPath, change.Path);
                break;
            case CommitFileRow { File: var file }:
                path = file.Path;
                isDeleted = file.IsDeleted;
                snapshot = new RepositoryFileSnapshot(
                    tab.RepoPath,
                    tab.CommitDetails.IsComparingCommits ? string.Empty : tab.CommitDetails.SelectedCommit?.Sha ?? string.Empty,
                    file.BlobOid ?? string.Empty,
                    file.Path,
                    null,
                    file.Kind,
                    Mode: file.Mode);
                break;
            default:
                return;
        }

        if (path is null || isDeleted || path.EndsWith('/') || path.EndsWith('\\'))
        {
            return;
        }

        await RunUiAsync(
            () => viewModel.FileActions.OpenInEditorAsync(
                tab.Session, viewModel.EditorCommand, snapshot, tab.LifetimeToken),
            PlatformText.OpenInEditor(viewModel.EditorCommand));
    }

    private static string ToRepoFullPath(RepoTabViewModel tab, string path) =>
        Path.Combine(
            tab.RepoPath,
            path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    internal static T? FindContextItem<T>(object? source, T? fallback) where T : class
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

    internal void ShowFileContextMenu(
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

        MenuItem AddFileAction(string header, Func<Task> action, string tip, string? blockedReason)
        {
            var menuItem = new MenuItem { Header = header, IsEnabled = blockedReason is null };
            ToolTip.SetTip(menuItem, blockedReason ?? tip);
            if (blockedReason is not null)
            {
                ToolTip.SetShowOnDisabled(menuItem, true);
            }

            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
            return menuItem;
        }

        var isCommitFile = commitFile is not null;
        var snapshot = isCommitFile
            ? new RepositoryFileSnapshot(
                tab.RepoPath,
                comparison ? string.Empty : tab.CommitDetails.SelectedCommit?.Sha ?? string.Empty,
                commitFile!.BlobOid ?? string.Empty,
                commitFile.Path,
                null,
                commitFile.Kind,
                Mode: commitFile.Mode)
            : RepositoryFileSnapshot.WorkingCopy(tab.RepoPath, path);
        var workingCheck = RepositoryPathSafety.CheckWorkingFile(tab.RepoPath, path);
        var actions = viewModel.FileActions;
        var token = tab.LifetimeToken;
        var openBlocked = isCommitFile
            ? DisabledActionRules.OpenSnapshotBlockedReason(snapshot)
            : DisabledActionRules.WorkingFileBlockedReason(workingCheck);
        AddFileAction(
            "Open",
            () => isCommitFile
                ? actions.OpenHistoricalAsync(tab.Session, snapshot, token)
                : actions.OpenWorkingAsync(tab.RepoPath, path, token),
            isCommitFile
                ? "Save a temporary copy of the file at this commit and open it with the default app. A Git LFS file opens as its pointer file, not its content. Potentially executable files and unknown file types ask for confirmation."
                : "Open the working file with the default app. It may include uncommitted changes. Potentially executable files and unknown file types ask for confirmation.",
            openBlocked);
        if (isCommitFile)
        {
            AddFileAction(
                "Save as…",
                () => actions.SaveAsAsync(tab.Session, snapshot, token),
                "Save the exact bytes of the file at this commit to a path you choose. A Git LFS file saves the pointer file, not its content.",
                DisabledActionRules.SaveAsBlockedReason(snapshot));
        }

        var editorLabel = PlatformText.OpenInEditor(viewModel.EditorCommand);
        var editorName = PlatformText.EditorName(viewModel.EditorCommand);
        var editorTarget = editorName.Length > 0 ? editorName : "the editor";
        var editorItem = AddFileAction(
            editorLabel,
            () => actions.OpenInEditorAsync(tab.Session, viewModel.EditorCommand, snapshot, token),
            isCommitFile
                ? $"Open the working file in {editorTarget}, not the file at this commit. It may include uncommitted changes."
                : $"Open the working file in {editorTarget}. It may include uncommitted changes.",
            DisabledActionRules.OpenInEditorBlockedReason(snapshot, tab.CurrentHeadSha(), workingCheck));
        MenuBuilder.SetDefault(editorItem, change?.IsDeleted != true && commitFile?.IsDeleted != true);
        AddFileAction(
            PlatformText.ShowInFolder,
            () => actions.ShowInFolderAsync(tab.RepoPath, path, token),
            isCommitFile
                ? $"Show the working file in {PlatformText.FileManager}, not the file at this commit."
                : $"Show the working file in {PlatformText.FileManager}.",
            DisabledActionRules.WorkingFileBlockedReason(workingCheck));
        flyout.Items.Add(new Separator());
        AddFileAction(
            "Copy path",
            () => CopyTextAsync(snapshot.Path),
            "Copy the repository-relative path of this file.",
            null);
        if (isCommitFile)
        {
            AddFileAction(
                "Copy SHA",
                () => CopyTextAsync(snapshot.CommitSha),
                "Copy the full SHA of the selected commit.",
                DisabledActionRules.CopyCommitShaBlockedReason(snapshot.CommitSha.Length > 0, comparison));
        }

        flyout.Items.Add(new Separator());
        var isSubmodule = change?.IsSubmodule == true || commitFile?.Kind == TreeEntryKind.Submodule;
        AddAction("File history", () => tab.FileHistory.OpenAsync(path, isSubmodule));
        if (commitFile is not null)
        {
            var snapshotSha = comparison ? null : tab.CommitDetails.SelectedCommit?.Sha;
            var blocked = DisabledActionRules.FileHistoryAtCommitBlockedReason(comparison, snapshotSha is not null);
            AddAction(
                "File history at this commit in Browse files",
                () => BrowserFlow.OpenFileHistoryAtCommitAsync(tab, snapshotSha ?? string.Empty, path, commitFile.Kind),
                isEnabled: blocked is null);
            SetDisabledHint(flyout, blocked);
        }
        else if (change is not null)
        {
            AddAction(
                "File history at HEAD in Browse files",
                () => BrowserFlow.OpenFileHistoryFromWorkingCopyAsync(
                    tab, path, isSubmodule ? TreeEntryKind.Submodule : TreeEntryKind.Blob));
        }

        AddBlameMenuItem(flyout, tab, change, commitFile, comparison);
        AddExternalDiffMenuItem(flyout, tab, change, commitFile);
        if (change is not null)
        {
            var discardBlocked = DisabledActionRules.DiscardBlockedReason(
                change.IsStaged, singleFile: true, anyFileInConflict: change.IsInConflict);
            flyout.Items.Add(new Separator());
            AddAction(
                change.IsNewOnDisk ? "Delete…" : "Discard changes…",
                () => ChangesOverlay.DiscardSelectedChangeAsync(tab, [change]),
                isEnabled: discardBlocked is null);
            SetDisabledHint(flyout, discardBlocked);
            ((MenuItem)flyout.Items[^1]!).Foreground = LookupBrush("WpDangerBrush");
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
        SetDisabledHint(menuItem, request is null ? "There is no diff to open for this file." : null);
        if (request is not null)
        {
            menuItem.Click += async (_, _) => await RunUiAsync(() => OpenExternalDiffAsync(tab, request), "External diff");
        }

        flyout.Items.Add(menuItem);
    }

    internal async void OnBranchContextRequested(object? sender, ContextRequestedEventArgs e)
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

    internal async Task ShowBranchContextMenuAsync(
        Control anchor,
        BranchItem branch,
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        var refs = await tab.Session.ReadRefsAsync();
        var remotes = await tab.GetRemotesAsync();
        var currentBranch = MenuBuilder.Literal(tab.Head.Branch ?? "HEAD");
        var hasUpstream = !string.IsNullOrWhiteSpace(branch.Upstream);
        var upstream = branch.Upstream ?? string.Empty;
        var upstreamDeleted = DeletedUpstream.Is(refs, branch.Name, upstream);
        var remoteNames = remotes.Select(item => item.Name).ToList();
        var remoteParts = RemoteBranchName.Split(remoteNames, upstream);
        var hasRemoteParts = remoteParts is not null;
        var (remote, remoteBranch) = remoteParts ?? (string.Empty, string.Empty);
        var flyout = new MenuFlyout();
        var menu = new MenuBuilder(flyout, RunUiAsync);
        var currentBlocked = branch.IsCurrent ? DisabledActionRules.CurrentBranchTargetReason : null;

        menu.Item(
            "Checkout",
            () => RunProgressCommandAsync(tab, ProgressTitle.For("Checkout"), (_, token) => viewModel.CheckoutBranchAsync(tab, branch.Name, token)),
            isEnabled: !branch.IsCurrent,
            disabledTip: DisabledActionRules.CurrentBranchCheckoutReason,
            isDefault: true);
        menu.Separator();

        menu.Item(
            $"Merge into {currentBranch}…",
            () => viewModel.Merge.ConfirmAndMergeAsync(tab, branch.Name),
            isEnabled: !branch.IsCurrent,
            disabledTip: currentBlocked);
        menu.Item(
            $"Rebase {currentBranch} onto this branch…",
            () => ConfirmAndRebaseBranchAsync(tab, branch.Name, branch.Name),
            isEnabled: !branch.IsCurrent,
            disabledTip: currentBlocked);
        menu.Item(
            "Compare with HEAD",
            () => viewModel.BranchCompare.CompareLocalBranchAsync(tab, branch.Name));
        menu.Separator();

        var pullBlocked = DisabledActionRules.PullBlockedReason(branch.IsCurrent, upstream, upstreamDeleted);
        menu.Item(
            hasUpstream ? $"Pull {MenuBuilder.Literal(upstream)}" : "Pull",
            () => viewModel.Pull.RunUpstreamAsync(tab),
            isEnabled: pullBlocked is null,
            disabledTip: pullBlocked,
            title: "Pull");
        var fastForwardBlocked = DisabledActionRules.FastForwardBlockedReason(
            branch.IsCurrent, upstream, hasRemoteParts, upstreamDeleted, branch.Ahead, branch.Behind);
        menu.Item(
            hasUpstream ? $"Fast-forward to {MenuBuilder.Literal(upstream)}" : "Fast-forward",
            () => RunProgressCommandAsync(
                tab,
                ProgressTitle.For("Fast-forward"),
                (output, token) => tab.FastForwardBranchAsync(remote, remoteBranch, branch.Name, output, token),
                kind: ProgressKind.Network),
            isEnabled: fastForwardBlocked is null,
            disabledTip: fastForwardBlocked,
            title: "Fast-forward");
        var pushBlocked = DisabledActionRules.PushBlockedReason(upstream, hasRemoteParts);
        menu.Item(
            hasUpstream ? $"Push to {MenuBuilder.Literal(upstream)}" : "Push",
            () => RunProgressCommandAsync(
                tab,
                ProgressTitle.For("Push"),
                (output, token) => tab.PushAsync(new PushOptions(remote, branch.Name, remoteBranch, Track: true), output, token),
                kind: ProgressKind.Network),
            isEnabled: pushBlocked is null,
            disabledTip: pushBlocked,
            title: "Push");

        var remoteMenu = menu.Submenu("Remote");
        foreach (var remoteItem in remotes)
        {
            var selectedRemote = remoteItem.Name;
            menu.ChildItem(
                remoteMenu,
                $"Push to {MenuBuilder.Literal(selectedRemote)}…",
                () => RunUiAsync(() => viewModel.Push.RunAsync(tab, branch.Name, selectedRemote), "Push"));
        }

        if (remotes.Count == 0)
        {
            menu.ChildItem(
                remoteMenu,
                "Push…",
                () => Task.CompletedTask,
                isEnabled: false,
                disabledTip: DisabledActionRules.NoRemoteReason);
        }

        menu.ChildSeparator(remoteMenu);
        foreach (var reference in refs
                     .Where(reference => reference.Kind == RefKind.RemoteBranch
                         && !reference.Name.EndsWith("/HEAD", StringComparison.Ordinal)
                         && RemoteBranchName.LocalName(remoteNames, reference.Name) == branch.Name)
                     .OrderBy(reference => reference.Name, StringComparer.OrdinalIgnoreCase))
        {
            var upstreamName = reference.Name;
            menu.ChildItem(
                remoteMenu,
                $"Track {MenuBuilder.Literal(upstreamName)}",
                () => RunProgressCommandAsync(
                    tab,
                    ProgressTitle.For(upstreamName),
                    (output, token) => tab.TrackBranchAsync(branch.Name, upstreamName, output, token)));
        }

        menu.ChildItem(remoteMenu, "Track other…", () => TrackBranchFromPromptAsync(tab, branch, remotes));
        menu.ChildItem(
            remoteMenu,
            "Stop tracking",
            () => RunProgressCommandAsync(
                tab,
                ProgressTitle.For("Stop tracking"),
                (output, token) => tab.UntrackBranchAsync(branch.Name, output, token)),
            isEnabled: hasUpstream,
            disabledTip: DisabledActionRules.NoUpstreamReason);

        var prIsBaseBranch = PullRequestBranchRule.IsBaseBranch(
            branch.Name,
            ResolveBaseBranchName(viewModel, tab));
        menu.Item(
            "Create pull request…",
            () => CreatePullRequestAsync(viewModel, tab, remote, branch.Name),
            isEnabled: hasRemoteParts && !prIsBaseBranch,
            disabledTip: prIsBaseBranch
                ? PullRequestBranchRule.BaseBranchHint(branch.Name)
                : DisabledActionRules.PushBlockedReason(upstream, hasRemoteParts));
        menu.Separator();

        menu.Item(
            "New branch from here…",
            () => viewModel.Branches.CreateAsync(tab, branch.Name));
        menu.Item(
            "New worktree…",
            () => viewModel.Worktree.CreateAsync(tab, preselectedBranch: branch.Name));
        menu.Separator();

        menu.Item("Copy branch name", () => CopyTextAsync(branch.Name));
        menu.Item(
            "Rename…",
            () => RenameBranchWithPromptAsync(tab, branch),
            gesture: new KeyGesture(Key.F2));
        menu.Item(
            "Delete…",
            () => viewModel.Branches.DeleteAsync(tab, branch),
            isEnabled: !branch.IsCurrent,
            disabledTip: DisabledActionRules.DeleteBranchBlockedReason(branch.IsCurrent),
            gesture: new KeyGesture(Key.Delete),
            foreground: LookupBrush("WpDangerBrush"));

        flyout.ShowAt(anchor, showAtPointer: showAtPointer);
    }

    internal static void SetDisabledHint(MenuFlyout flyout, string? reason) =>
        SetDisabledHint(flyout.Items[^1] as MenuItem, reason);

    internal static void SetDisabledHint(MenuItem? item, string? reason)
    {
        if (item is null || reason is null)
        {
            return;
        }

        ToolTip.SetShowOnDisabled(item, true);
        ToolTip.SetTip(item, reason);
    }

    internal async void OnHistoryContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || sender is not Control control)
            {
                return;
            }

            var commit = FindContextItem<HistoryRow>(e.Source, tab.CommitDetails.SelectedCommit);
            if (commit is null)
            {
                return;
            }

            e.Handled = true;
            await ShowHistoryContextMenuAsync(control, commit, viewModel, tab, showAtPointer: true);
        }, "Commit actions");
    }

    internal async Task ShowHistoryContextMenuAsync(
        Control control,
        HistoryRow commit,
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        var eligibility = tab.GetCachedRewriteEligibility(commit);
        var currentBranch = MenuBuilder.Literal(tab.Head.Branch ?? "HEAD");
        var flyout = new MenuFlyout();
        var menu = new MenuBuilder(flyout, RunUiAsync);
        var danger = LookupBrush("WpDangerBrush");

        menu.Item("Open in new window", () =>
        {
            CommitWindows(viewModel).Open(tab, commit);
            return Task.CompletedTask;
        }, isDefault: true);
        menu.Item("Browse files at this commit", () => BrowserFlow.OpenAtCommitAsync(tab, commit.Sha));
        menu.Separator();

        menu.Item("Create branch…",
            () => viewModel.Branches.CreateAsync(tab, commit.Sha, $"{commit.ShortSha} ({commit.Subject})"));
        menu.Item("Create tag…", () => viewModel.Tags.CreateAsync(tab, commit.Sha, commit.ShortSha, commit.Subject));
        menu.Item("Create worktree…", () => viewModel.Worktree.CreateAsync(tab, commit.Sha));
        menu.Separator();

        menu.Item("Cherry-pick…", async () =>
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

            await RunProgressCommandAsync(tab, ProgressTitle.For("Cherry-pick"), (output, token) => tab.CherryPickAsync(commit.Sha, output, token));
        }, isEnabled: !commit.IsHead, disabledTip: DisabledActionRules.HeadCommitReason, title: "Cherry-pick");
        menu.Item("Revert…", async () =>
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

            await RunProgressCommandAsync(tab, ProgressTitle.For("Revert"), (output, token) => tab.RevertAsync(commit.Sha, output, token));
        }, title: "Revert");
        menu.Item($"Merge into {currentBranch}…",
            () => viewModel.Merge.ConfirmAndMergeAsync(tab, commit.Sha, $"{commit.ShortSha} ({commit.Subject})"),
            isEnabled: !commit.IsHead, disabledTip: DisabledActionRules.HeadCommitReason,
            title: "Merge");
        menu.Item("Checkout detached…", async () =>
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
                ProgressTitle.For("Checkout detached"),
                (_, token) => tab.CheckoutDetachedAsync(commit.Sha, token));
        }, isEnabled: !commit.IsHead, disabledTip: DisabledActionRules.HeadCommitReason, title: "Checkout detached");
        menu.Separator();

        var commitLabel = $"{commit.ShortSha} ({commit.Subject})";
        var reset = menu.Submenu($"Reset {currentBranch} to here");
        menu.ChildItem(reset, "Soft, keep staged…",
            () => ConfirmAndResetAsync(tab, commit.Sha, commit.ShortSha, commitLabel, ResetMode.Soft, "Changes stay staged."),
            title: "Reset soft");
        menu.ChildItem(reset, "Mixed, keep in working tree…",
            () => ConfirmAndResetAsync(tab, commit.Sha, commit.ShortSha, commitLabel, ResetMode.Mixed, "Changes stay in the working tree."),
            title: "Reset mixed");
        menu.ChildSeparator(reset);
        menu.ChildItem(reset, "Hard, discard changes…",
            () => ConfirmAndResetAsync(tab, commit.Sha, commit.ShortSha, commitLabel, ResetMode.Hard, "Changes are discarded."),
            title: "Reset hard",
            foreground: danger);

        var rewriteBlocked = eligibility is { CanRewrite: false }
            ? eligibility.Reason
            : DisabledActionRules.RewriteBlockedReason(tab.HasOperationBanner);
        var fixupBlocked = rewriteBlocked
            ?? (eligibility is { IsRoot: true } ? DisabledActionRules.FixupRootCommitHint : null);
        var editHistory = menu.Submenu("Edit history");
        menu.ChildItem(editHistory, "Reword…", () => viewModel.Rewrite.RewordAsync(tab, commit),
            isEnabled: rewriteBlocked is null, disabledTip: rewriteBlocked);
        menu.ChildItem(editHistory, "Fixup into previous", () => viewModel.Rewrite.FixupAsync(tab, commit),
            isEnabled: fixupBlocked is null, disabledTip: fixupBlocked);
        menu.ChildItem(editHistory, "Drop…", () => viewModel.Rewrite.DropAsync(tab, commit),
            isEnabled: rewriteBlocked is null, disabledTip: rewriteBlocked, foreground: danger);
        menu.ChildSeparator(editHistory);
        var rebaseBlocked = DisabledActionRules.InteractiveRebaseBlockedReason(tab.HasOperationBanner, commit.IsHead, commit.Parents.Count);
        menu.ChildItem(
            editHistory,
            "Rebase interactively…",
            () => viewModel.Rewrite.RebaseInteractivelyAsync(tab, commit),
            isEnabled: rebaseBlocked is null,
            disabledTip: rebaseBlocked);
        menu.Separator();

        menu.Item("Copy SHA", () => CopyTextAsync(commit.Sha));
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
        var hard = mode == ResetMode.Hard;
        await tab.RefreshStatusAsync();
        var branchPushed = await new CommitOps(tab.Session.Runner).TryIsHeadOnRemoteAsync(tab.RepoPath);
        var scan = hard ? await tab.ScanHardResetAsync(targetRev) : null;
        var question = scan is null
            ? ResetQuestion.Move(tab.BranchName, displayName, detail, branchPushed)
            : ResetQuestion.Hard(
                shortName,
                await tab.ReadHardResetChangesAsync(targetRev),
                scan,
                PlatformShell.TrashName,
                branchPushed);
        var ok = await ShowTabDialogAsync<bool>(tab, new ConfirmDialog(
            label,
            question.Question,
            question.Detail,
            "Reset",
            hard,
            question.Items,
            blockedReason: scan?.Refusal));
        if (!ok)
        {
            return;
        }

        await RunProgressCommandAsync(
            tab,
            ProgressTitle.For(label),
            (_, token) => scan is null
                ? tab.ResetAsync(targetRev, mode, token)
                : tab.ResetHardAsync(targetRev, scan.Files, token));
    }
}
