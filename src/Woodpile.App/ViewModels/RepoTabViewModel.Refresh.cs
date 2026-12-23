using System.Collections.ObjectModel;
using System.Diagnostics;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    public event Action? StatusApplied;

    public bool IsApplyingStatus { get; private set; }

    private bool _reloadWorkingDiffAfterStatus;
    private long _lastOwnHistoryReloadAt;

    private async Task RefreshForChangeAsync(RepoChangeKind kind)
    {
        if ((kind & RepoChangeKind.Status) != 0)
        {
            await RefreshStatusAsync();
        }

        if ((kind & RepoChangeKind.Worktrees) != 0)
        {
            await RefreshWorktreesAsync();
        }

        if ((kind & RepoChangeKind.Refs) != 0)
        {
            var refsChanged = await RefreshRefsAsync();
            if (refsChanged && Environment.TickCount64 - _lastOwnHistoryReloadAt >= 1000)
            {
                CancelHistoryLoad();
                App.FireAndForget(LoadHistoryAsync(), "Load history");
            }
        }

        if ((kind & RepoChangeKind.Submodules) != 0)
        {
            await RefreshSubmodulesAsync();
        }
    }

    public async Task RefreshInfoAsync(CancellationToken cancellationToken = default)
    {
        _bulkInfoRefresh = true;
        try
        {
            await RefreshStatusAsync(cancellationToken);
            await RefreshWorktreesAsync(cancellationToken);
            await RefreshRefsAsync(cancellationToken);
            await RefreshSubmodulesAsync(cancellationToken);
        }
        finally
        {
            _bulkInfoRefresh = false;
        }

        if (_refsLoaded)
        {
            await RebuildSidebarAsync();
        }
    }

    public async Task RefreshStatusAsync(CancellationToken cancellationToken = default)
    {
        var generation = ++_statusGeneration;
        var statusWatch = Stopwatch.StartNew();
        var status = await Session.ReadStatusAsync(IgnoreDirtySubmodules, cancellationToken);
        statusWatch.Stop();
        if (generation != _statusGeneration)
        {
            return;
        }

        var headSha = string.Empty;
        if (status.Branch is null)
        {
            headSha = (await Session.ReadHeadAsync(cancellationToken)).Sha ?? string.Empty;
            if (generation != _statusGeneration)
            {
                return;
            }
        }

        _lastStatus = status;
        HeadSha = headSha;
        ApplyStatus(status);
        await FillPendingMessageAsync(cancellationToken);
        UpdateCurrentWorktreeStatus(status);
        UpdateRewriteState();
        if (!_healthChecked)
        {
            _healthChecked = true;
            App.FireAndForget(CheckRepositoryHealthAsync(statusWatch.ElapsedMilliseconds), "Repository health check");
        }
    }

    private void ApplyStatus(RepoStatus status)
    {
        var previousSelection = SelectedChanges;
        BranchName = status.Branch ?? "detached HEAD";
        Upstream = status.Upstream ?? string.Empty;
        Ahead = status.Ahead;
        Behind = status.Behind;
        _repoState = status.State;
        var changedFileCount = CountChangedFiles(status.Changes);
        ChangesCount = changedFileCount;
        ChangesSummary = changedFileCount == 1
            ? "1 changed file"
            : $"{changedFileCount} changed files";

        var selectedPath = SelectedChange?.Path;
        var selectedIsStaged = SelectedChange?.IsStaged == true;
        var unmergedCount = 0;
        IsApplyingStatus = true;
        try
        {
            var staged = new List<FileChangeItem>();
            var unstaged = new List<FileChangeItem>();
            var unmergedPaths = new List<string>();
            foreach (var change in status.Changes)
            {
                var item = new FileChangeItem(change.Path, change.OldPath, StatusLetter(change.Status), change.IsStaged);
                if (change.IsStaged)
                {
                    staged.Add(item);
                }
                else
                {
                    unstaged.Add(item);
                }

                if (change.Status == FileChangeStatus.Unmerged)
                {
                    unmergedPaths.Add(change.Path);
                }
            }

            StagedChanges = new ObservableCollection<FileChangeItem>(staged);
            UnstagedChanges = new ObservableCollection<FileChangeItem>(unstaged);
            ConflictFiles = new ObservableCollection<ConflictFileItem>(BuildConflictRows(status, unmergedPaths));
            unmergedCount = unmergedPaths.Count;
        }
        finally
        {
            IsApplyingStatus = false;
        }

        HasStagedChanges = StagedChanges.Count > 0;
        HasUnstagedChanges = UnstagedChanges.Count > 0;
        StagedHeader = $"STAGED ({StagedChanges.Count})";
        UnstagedHeader = $"UNSTAGED ({UnstagedChanges.Count})";
        UpdateCommitState();

        var reloadWorkingDiff = _reloadWorkingDiffAfterStatus;
        _reloadWorkingDiffAfterStatus = false;
        if (selectedPath is null)
        {
            SelectedChange = null;
        }
        else
        {
            // A partly staged file is in both lists. Stay on the side that the user looks at.
            var sameSide = selectedIsStaged ? StagedChanges : UnstagedChanges;
            var otherSide = selectedIsStaged ? UnstagedChanges : StagedChanges;
            var replacement = sameSide.FirstOrDefault(item => string.Equals(item.Path, selectedPath, StringComparison.Ordinal))
                ?? otherSide.FirstOrDefault(item => string.Equals(item.Path, selectedPath, StringComparison.Ordinal));
            if (replacement is null)
            {
                SelectedChange = null;
            }
            else if (!Equals(replacement, SelectedChange))
            {
                SelectedChange = replacement;
            }
            else
            {
                _workingChange = replacement;
                if (reloadWorkingDiff)
                {
                    App.FireAndForget(LoadWorkingDiffAsync(replacement), "Load working diff");
                }
                else if (_workingDiffFile is not null)
                {
                    App.FireAndForget(RefreshWorkingDiffAfterStatusAsync(replacement), "Refresh working diff");
                }
            }
        }

        RestoreMultipleSelection(previousSelection, selectedPath);

        ApplyOperationBanner(status, unmergedCount);

        UpdateCurrentBranchInBranches(status);
        StatusApplied?.Invoke();
    }

    private void RestoreMultipleSelection(IReadOnlyList<FileChangeItem> previous, string? primaryPath)
    {
        var restored = ChangeSelection.Restore(previous, StagedChanges, UnstagedChanges);
        if (restored.Count > 0)
        {
            var primary = restored.Find(item => string.Equals(item.Path, primaryPath, StringComparison.Ordinal))
                ?? restored[^1];
            SetSelectedChanges(restored, primary);
        }
    }

    private void UpdateCurrentBranchInBranches(RepoStatus status)
    {
        if (!_refsLoaded)
        {
            return;
        }

        var changed = false;
        for (var i = 0; i < _allBranches.Count; i++)
        {
            var branch = _allBranches[i];
            var isCurrent = status.Branch is not null
                && string.Equals(branch.Name, status.Branch, StringComparison.Ordinal);
            var updated = branch;
            if (updated.IsCurrent != isCurrent)
            {
                updated = updated with { IsCurrent = isCurrent };
            }

            if (isCurrent
                && (updated.Ahead != status.Ahead
                    || updated.Behind != status.Behind
                    || !string.Equals(updated.Upstream, status.Upstream, StringComparison.Ordinal)))
            {
                updated = updated with
                {
                    Upstream = status.Upstream,
                    Ahead = status.Ahead,
                    Behind = status.Behind,
                };
            }

            if (!Equals(updated, branch))
            {
                _allBranches[i] = updated;
                changed = true;
            }
        }

        if (changed && !_bulkInfoRefresh)
        {
            UpdateCurrentBranchRows();
        }

        var opened = ExpandCurrentBranchFolders();
        if (!_bulkInfoRefresh && (opened || (changed && _sidebarBuildPending)))
        {
            App.FireAndForget(RebuildSidebarAsync(), "Filter sidebar");
        }
    }

    private void UpdateCurrentBranchRows()
    {
        if (Branches.Count == 0)
        {
            return;
        }

        var branchByName = _allBranches.ToDictionary(branch => branch.Name, StringComparer.Ordinal);
        var replaced = new List<(int Index, BranchItem Row)>();
        for (var i = 0; i < Branches.Count; i++)
        {
            var row = Branches.RowAt(i);
            if (row is SidebarFolderRow folder)
            {
                if (!folder.IsExpanded)
                {
                    folder.ContainsCurrent = ContainsCurrentBranch(folder);
                }

                continue;
            }

            if (row is not BranchItem visible || !branchByName.TryGetValue(visible.Name, out var branch))
            {
                continue;
            }

            var updated = visible with
            {
                IsCurrent = branch.IsCurrent,
                Upstream = branch.Upstream,
                Ahead = branch.Ahead,
                Behind = branch.Behind,
            };
            if (!Equals(updated, visible))
            {
                replaced.Add((i, updated));
            }
        }

        if (replaced.Count == 0)
        {
            return;
        }

        // A replaced row loses the list selection. The view restores it between these events.
        SidebarRowsChanging?.Invoke();
        foreach (var (index, updated) in replaced)
        {
            Branches.ReplaceAt(index, updated);
        }

        SidebarRowsChanged?.Invoke();
    }

    private void UpdateCurrentWorktreeStatus(RepoStatus status)
    {
        var path = NormalizePath(RepoPath);
        if (!_worktreeItemsByPath.TryGetValue(path, out var item))
        {
            return;
        }

        var changesCount = CountChangedFiles(status.Changes);
        item.ChangesCount = changesCount;
        item.ChangesText = FormatChangesCount(changesCount);
        if (_worktreeMonitors.TryGetValue(path, out var monitor))
        {
            monitor.LastChangesCount = changesCount;
            monitor.LastStatusUtc = DateTime.UtcNow;
        }
    }

    public async Task RefreshWorktreesAsync(CancellationToken cancellationToken = default)
    {
        var generation = ++_worktreesGeneration;
        var worktrees = await TryReadWorktreesAsync(cancellationToken);
        if (generation != _worktreesGeneration)
        {
            return;
        }

        var status = _lastStatus;
        if (status is null)
        {
            status = await Session.ReadStatusAsync(IgnoreDirtySubmodules, cancellationToken);
            if (generation != _worktreesGeneration)
            {
                return;
            }
        }

        await UpdateWorktreeItemsAsync(worktrees, _lastStatus ?? status, generation, cancellationToken);
        if (generation != _worktreesGeneration)
        {
            return;
        }

        if (UpdateBranchWorktreeMap(worktrees) && _refsLoaded && !_bulkInfoRefresh)
        {
            await RebuildSidebarAsync();
        }
    }

    public async Task<bool> RefreshRefsAsync(CancellationToken cancellationToken = default)
    {
        var generation = ++_refsGeneration;
        var snapshot = await Session.ReadRefsSnapshotAsync(cancellationToken);
        if (generation != _refsGeneration)
        {
            return false;
        }

        var changed = !_refsLoaded || !string.Equals(snapshot.RawOutput, _lastRefsOutput, StringComparison.Ordinal);
        if (changed)
        {
            _lastRefsOutput = snapshot.RawOutput;
            _refsLoaded = true;
            BuildRefLists(snapshot.Refs);
            ExpandCurrentBranchFolders();
            if (!_bulkInfoRefresh)
            {
                await RebuildSidebarAsync();
            }

            RefsChanged?.Invoke();
        }

        await RefreshStashesAsync(generation, cancellationToken);
        return changed;
    }

    private void BuildRefLists(IReadOnlyList<RefInfo> refs)
    {
        _allBranches.Clear();
        _allRemoteRefs.Clear();
        _allTags.Clear();
        var currentBranch = _lastStatus?.Branch;
        foreach (var reference in refs)
        {
            if (reference.Kind == RefKind.LocalBranch)
            {
                _allBranches.Add(new BranchItem(
                    reference.Name,
                    reference.IsCurrent
                        || (currentBranch is not null && string.Equals(reference.Name, currentBranch, StringComparison.Ordinal)),
                    Sha: reference.TargetSha,
                    Upstream: reference.Upstream,
                    Ahead: reference.Ahead,
                    Behind: reference.Behind));
            }
            else if (reference.Kind == RefKind.RemoteBranch && !reference.Name.EndsWith("/HEAD", StringComparison.Ordinal))
            {
                _allRemoteRefs.Add((reference.Name, reference.TargetSha));
            }
            else if (reference.Kind == RefKind.Tag)
            {
                _allTags.Add((reference.Name, reference.TargetSha));
            }
        }

        _allBranches.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        _allRemoteRefs.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        _allTags.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
    }

    private async Task RefreshStashesAsync(int generation, CancellationToken cancellationToken)
    {
        try
        {
            var stashes = await new StashOps(Session.Runner).ListAsync(RepoPath, cancellationToken);
            if (generation != _refsGeneration)
            {
                return;
            }

            Stashes = new ObservableCollection<StashEntry>(stashes);
            StashHeader = $"STASH ({Stashes.Count})";
            StashCount = Stashes.Count;
        }
        catch (GitException)
        {
            if (generation != _refsGeneration)
            {
                return;
            }

            Stashes = [];
            StashHeader = "STASH";
            StashCount = 0;
        }
    }

    private async Task RefreshSubmodulesAsync(CancellationToken cancellationToken = default)
    {
        var generation = ++_submodulesGeneration;
        try
        {
            var submodules = await Session.ReadSubmodulesAsync(cancellationToken);
            if (generation != _submodulesGeneration)
            {
                return;
            }

            var items = submodules
                .Select(submodule => new SubmoduleItem(submodule.Path, submodule.Sha, submodule.State))
                .ToList();
            Submodules = new ObservableCollection<SubmoduleItem>(items);
            SubmodulesHeader = $"SUBMODULES ({Submodules.Count})";
            SubmodulesCount = Submodules.Count;
            HasSubmoduleChanges = submodules.Any(submodule =>
                submodule.State is SubmoduleState.Modified or SubmoduleState.Conflict);
        }
        catch (GitException)
        {
            if (generation != _submodulesGeneration)
            {
                return;
            }

            HasSubmoduleChanges = false;
        }
    }
}
