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
        var commitSha = tab.IsComparingCommits ? string.Empty : tab.SelectedCommit?.Sha ?? string.Empty;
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

        AddAction(
            "Copy paths",
            () => CopyTextAsync(string.Join(Environment.NewLine, files.Select(file => file.Path))));
        if (folder is not null && CommitTree(tab) is { } tree)
        {
            AddFolderItems(flyout, tree, folder);
        }

        flyout.ShowAt(anchor, showAtPointer: true);
    }

    private void ShowMultiChangeContextMenu(
        Control anchor,
        RepoTabViewModel tab,
        IReadOnlyList<FileChangeItem> items,
        FileFolderRow? folder)
    {
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true)
        {
            var menuItem = new MenuItem { Header = header, IsEnabled = isEnabled };
            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        AddAction(items.All(item => item.IsStaged) ? "Unstage" : "Stage", () => ToggleStageFilesAsync(tab, items));
        var discardBlocked = DisabledActionRules.DiscardBlockedReason(
            items.Any(item => item.IsStaged), anyFileInConflict: items.Any(item => item.Status == 'U'));
        var touched = DiscardTargets.CountTouched(items, path => Path.Exists(Path.Combine(ToRepoFullPath(tab, path), ".git")));
        var count = touched == 1 ? "1 file" : $"{touched} files";
        var discardHeader = items.All(item => item.IsNewOnDisk)
            ? $"Delete {count}\u2026"
            : $"Discard {count}\u2026";
        var fromFolder = tab.SelectedChangeRows.OfType<FileFolderRow>().Any();
        AddAction(discardHeader, () => DiscardSelectedChangeAsync(tab, items, fromFolder), isEnabled: discardBlocked is null);
        SetDisabledHint(flyout, discardBlocked);

        AddAction(
            "Copy paths",
            () => CopyTextAsync(string.Join(Environment.NewLine, items.Select(item => item.Path))));
        if (folder is not null && ChangeTree(tab, folder.IsStaged == true) is { } tree)
        {
            AddFolderItems(flyout, tree, folder);
        }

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
                    tab.IsComparingCommits ? string.Empty : tab.SelectedCommit?.Sha ?? string.Empty,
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
                comparison ? string.Empty : tab.SelectedCommit?.Sha ?? string.Empty,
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
                "Save as...",
                () => actions.SaveAsAsync(tab.Session, snapshot, token),
                "Save the exact bytes of the file at this commit to a path you choose. A Git LFS file saves the pointer file, not its content.",
                DisabledActionRules.SaveAsBlockedReason(snapshot));
        }

        var editorLabel = PlatformText.OpenInEditor(viewModel.EditorCommand);
        var editorName = PlatformText.EditorName(viewModel.EditorCommand);
        var editorTarget = editorName.Length > 0 ? editorName : "the editor";
        AddFileAction(
            editorLabel,
            () => actions.OpenInEditorAsync(tab.Session, viewModel.EditorCommand, snapshot, token),
            isCommitFile
                ? $"Open the working file in {editorTarget}, not the file at this commit. It may include uncommitted changes."
                : $"Open the working file in {editorTarget}. It may include uncommitted changes.",
            DisabledActionRules.OpenInEditorBlockedReason(snapshot, tab.CurrentHeadSha(), workingCheck));
        AddFileAction(
            PlatformText.ShowInFolder,
            () => actions.ShowInFolderAsync(tab.RepoPath, path, token),
            isCommitFile
                ? $"Show the working file in {PlatformText.FileManager}, not the file at this commit."
                : $"Show the working file in {PlatformText.FileManager}.",
            DisabledActionRules.WorkingFileBlockedReason(workingCheck));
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
        AddAction("File history", () => tab.FileHistory.OpenAsync(path));
        if (commitFile is not null)
        {
            var snapshotSha = comparison ? null : tab.SelectedCommit?.Sha;
            var blocked = DisabledActionRules.FileHistoryAtCommitBlockedReason(comparison, snapshotSha is not null);
            AddAction(
                "File history at this commit in Browse files",
                () => BrowserFlow.OpenFileHistoryAtCommitAsync(tab, snapshotSha ?? string.Empty, path),
                isEnabled: blocked is null);
            SetDisabledHint(flyout, blocked);
        }
        else if (change is not null)
        {
            AddAction(
                "File history at HEAD in Browse files",
                () => BrowserFlow.OpenFileHistoryFromWorkingCopyAsync(tab, path));
        }

        AddBlameMenuItem(flyout, tab, change, commitFile, comparison);
        AddExternalDiffMenuItem(flyout, tab, change, commitFile);
        if (change is not null)
        {
            var discardBlocked = DisabledActionRules.DiscardBlockedReason(
                change.IsStaged, singleFile: true, anyFileInConflict: change.Status == 'U');
            AddAction(
                change.IsNewOnDisk ? "Delete" : "Discard changes...",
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
        var refs = await tab.Session.ReadRefsAsync();
        var remotes = await tab.GetRemotesAsync();
        var currentBranch = tab.BranchName;
        var hasUpstream = !string.IsNullOrWhiteSpace(branch.Upstream);
        var upstream = branch.Upstream ?? string.Empty;
        var upstreamDeleted = DeletedUpstream.Is(refs, branch.Name, upstream);
        var remoteNames = remotes.Select(item => item.Name).ToList();
        var remoteParts = RemoteBranchName.Split(remoteNames, upstream);
        var hasRemoteParts = remoteParts is not null;
        var (remote, remoteBranch) = remoteParts ?? (string.Empty, string.Empty);
        var flyout = new MenuFlyout();

        void AddAction(
            string header,
            Func<Task> action,
            bool isEnabled = true,
            IBrush? foreground = null,
            KeyGesture? gesture = null,
            string? title = null)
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

            item.Click += async (_, _) => await RunUiAsync(action, title ?? header);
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
            () => viewModel.Merge.ConfirmAndMergeAsync(tab, branch.Name),
            isEnabled: !branch.IsCurrent);
        AddAction(
            $"Rebase {currentBranch} onto this branch...",
            () => ConfirmAndRebaseBranchAsync(tab, branch.Name, branch.Name),
            isEnabled: !branch.IsCurrent);
        flyout.Items.Add(new Separator());

        AddAction(
            hasUpstream ? $"Pull {upstream}" : "Pull",
            () => viewModel.Pull.RunUpstreamAsync(tab),
            isEnabled: branch.IsCurrent && hasUpstream && !upstreamDeleted,
            title: "Pull");
        SetDisabledHint(flyout, branch.IsCurrent && upstreamDeleted ? DisabledActionRules.DeletedUpstreamReason(upstream) : null);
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
                () => RunUiAsync(() => viewModel.Push.RunAsync(tab, branch.Name, selectedRemote), "Push"));
        }

        if (remotes.Count == 0)
        {
            pushToItem.Items.Add(new MenuItem { Header = "No remotes", IsEnabled = false });
        }

        var trackItem = AddSubmenu("Track remote branch");
        foreach (var reference in refs
                     .Where(reference => reference.Kind == RefKind.RemoteBranch
                         && !reference.Name.EndsWith("/HEAD", StringComparison.Ordinal)
                         && RemoteBranchName.LocalName(remoteNames, reference.Name) == branch.Name)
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
            () => viewModel.Worktree.ShowBranchDiffAsync(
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
            () => viewModel.Worktree.CreateAsync(tab, preselectedBranch: branch.Name));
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
        AddAction("Browse files at this commit", () => BrowserFlow.OpenAtCommitAsync(tab, commit.Sha));
        AddAction("Create branch...",
            () => OpenCreateBranchDialogAsync(viewModel, tab, commit.Sha, $"{commit.ShortSha} ({commit.Subject})"));
        AddAction("Create tag...", () => OpenCreateTagDialogAsync(viewModel, tab, commit.Sha, commit.ShortSha, commit.Subject));
        AddAction("Create worktree...", () => viewModel.Worktree.CreateAsync(tab, commit.Sha));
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
            () => viewModel.Merge.ConfirmAndMergeAsync(tab, commit.Sha, $"{commit.ShortSha} ({commit.Subject})"),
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
        var hard = mode == ResetMode.Hard;
        await tab.RefreshStatusAsync();
        var branchPushed = await new CommitOps(tab.Session.Runner).TryIsHeadOnRemoteAsync(tab.RepoPath);
        var scan = hard ? await tab.ScanHardResetAsync(targetRev) : null;
        var question = scan is null
            ? ResetQuestion.Move(tab.BranchName, displayName, detail, branchPushed)
            : ResetQuestion.Hard(
                shortName,
                (await tab.Session.ReadStatusAsync()).Changes,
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
            label,
            (output, token) => scan is null
                ? tab.ResetAsync(targetRev, mode, output, token)
                : tab.ResetHardAsync(targetRev, scan.Files, token));
    }
}
