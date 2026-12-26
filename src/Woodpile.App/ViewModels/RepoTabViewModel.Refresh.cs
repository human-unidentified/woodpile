using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    public event Action? StatusApplied;

    public bool IsApplyingStatus { get; private set; }

    private bool _reloadWorkingDiffAfterStatus;

    // What the shown history was built from. An own refresh can read a change of another program first.
    private (string? Refs, string DetachedSha) _historyVersion;

    // The tips of the shown or running load. Null when they are not known or the load failed.
    private HistoryTips? _historyTips;

    private Task _historyUpdate = Task.CompletedTask;
    private int _runningCommands;
    private bool _historyCheckDeferred;
    private readonly RefreshRetry _refreshRetry = new();

    // An own command updates the history at its end, so a load in the middle of one is wasted.
    private void ReloadHistoryIfOutdated()
    {
        if (_runningCommands > 0)
        {
            _historyCheckDeferred = true;
            return;
        }

        if (_disposed || _historyVersion == (_lastRefsOutput, HeadSha))
        {
            return;
        }

        UpdateHistory(HistoryTips.NeedsReload(_historyTips, ReadCurrentTips()));
    }

    private void UpdateHistory(bool needsLoad)
    {
        _historyUpdate = needsLoad ? LoadHistoryAsync() : UpdateHistoryLabelsAsync();
        _ui.Observe(_historyUpdate, needsLoad ? "Load history" : "Update history labels");
    }

    private HistoryTips? ReadCurrentTips() =>
        HistoryTips.Create(ShowAllBranches, _lastRefs, CurrentHeadSha(), ReadShallowStamp());

    private string? CurrentHeadSha() =>
        _lastRefs.FirstOrDefault(reference => reference.IsCurrent)?.TargetSha ?? (HeadSha.Length > 0 ? HeadSha : null);

    private string ReadShallowStamp()
    {
        var shallow = new FileInfo(Path.Combine(Session.CommonDir, "shallow"));
        return shallow.Exists ? $"{shallow.Length} {shallow.LastWriteTimeUtc.Ticks}" : string.Empty;
    }

    private async Task RefreshForChangeAsync(RepoChangeKind kind)
    {
        var (failed, error) = await RefreshParts.RunAsync(kind, async part =>
        {
            try
            {
                await RefreshPartAsync(part, CancellationToken.None);
            }
            finally
            {
                // The status brings a new detached HEAD, also when another refresh already read the refs.
                if (part == RepoChangeKind.Refs || (part == RepoChangeKind.Status && (kind & RepoChangeKind.Refs) == 0))
                {
                    ReloadHistoryIfOutdated();
                }
            }
        });
        var (again, report) = _refreshRetry.After(kind, failed);
        OnRepositoryChanged(this, again);

        if (report && error is not null)
        {
            RefreshFailed?.Invoke(UiErrors.Failed("Could not refresh all parts of the view. Press F5.", error));
        }
    }

    private Task RefreshPartAsync(RepoChangeKind part, CancellationToken cancellationToken) => part switch
    {
        RepoChangeKind.Status => RefreshStatusAsync(cancellationToken),
        RepoChangeKind.Worktrees => RefreshWorktreesAsync(cancellationToken),
        RepoChangeKind.Refs => RefreshRefsAsync(cancellationToken),
        _ => RefreshSubmodulesAsync(cancellationToken),
    };

    /// <summary>Refreshes every part, then throws the first error.</summary>
    public async Task RefreshInfoAsync(CancellationToken cancellationToken = default)
    {
        RepoChangeKind failed;
        Exception? error;
        _bulkInfoRefresh = true;
        try
        {
            (failed, error) = await RefreshParts.RunAsync(RefreshParts.All, part => RefreshPartAsync(part, cancellationToken));
        }
        finally
        {
            _bulkInfoRefresh = false;
        }

        _refreshRetry.After(RefreshParts.All, failed);
        if (_refsLoaded)
        {
            await RebuildSidebarAsync();
        }

        if (error is not null)
        {
            ExceptionDispatchInfo.Throw(error);
        }
    }

    public event Action<string>? RefreshFailed;

    private string? _unseenRefreshError;

    /// <summary>Keeps the message of a tab that is not active until the user opens the tab.</summary>
    public void KeepRefreshError(string text) => _unseenRefreshError = text;

    /// <returns>The kept message, or null when all parts work again.</returns>
    public string? TakeRefreshError()
    {
        var text = _refreshRetry.Failed == RepoChangeKind.None ? null : _unseenRefreshError;
        _unseenRefreshError = null;
        return text;
    }

    /// <summary>
    /// Shows the state after a command. The history loads again only when its commits changed.
    /// The labels always update: the name of a worktree can change without a change of a ref.
    /// </summary>
    public async Task FinishCommandAsync()
    {
        await RefreshAfterCommandAsync();
        if (!_disposed)
        {
            UpdateHistory(HistoryAfterCommand.NeedsLoad(_historyTips, ReadCurrentTips(), _refreshRetry.Failed));
        }
    }

    /// <summary>A failed refresh is not reported as an error of the command.</summary>
    private async Task RefreshAfterCommandAsync()
    {
        try
        {
            await RefreshInfoAsync(CancellationToken.None);
        }
        catch (Exception exception) when (RefreshParts.IsReadError(exception))
        {
            ReportFailedRefresh(exception);
        }
    }

    private async Task RefreshStatusAfterCommandAsync()
    {
        var (failed, error) = await RefreshParts.RunAsync(RepoChangeKind.Status, part => RefreshPartAsync(part, CancellationToken.None));
        _refreshRetry.After(RepoChangeKind.Status, failed);
        if (error is not null)
        {
            ReportFailedRefresh(error);
        }
    }

    private void ReportFailedRefresh(Exception exception) =>
        RefreshFailed?.Invoke(UiErrors.Failed("The command finished, but the view could not refresh. Press F5.", exception));

    public Task RefreshStatusAsync(CancellationToken cancellationToken = default) =>
        RefreshStatusAsync(evenIfNewerRuns: false, cancellationToken);

    /// <summary>
    /// After this call the tab shows a status that is not older than the call. Use it before a dialog that names the
    /// current branch: in the background the tab refreshes late, so another program can have changed it.
    /// </summary>
    public Task ShowCurrentStatusAsync() => RefreshStatusAsync(evenIfNewerRuns: true, CancellationToken.None);

    private async Task RefreshStatusAsync(bool evenIfNewerRuns, CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        var generation = ++_statusGeneration;
        var statusWatch = Stopwatch.StartNew();
        var status = await Session.ReadStatusAsync(IgnoreDirtySubmodules, cancellationToken);
        statusWatch.Stop();
        if (IsOutdated())
        {
            return;
        }

        var headSha = string.Empty;
        if (status.Branch is null)
        {
            headSha = (await Session.ReadHeadAsync(cancellationToken)).Sha ?? string.Empty;
            if (IsOutdated())
            {
                return;
            }
        }

        _shownStatusGeneration = generation;
        _lastStatus = status;
        HeadSha = headSha;
        HasNoCommits = status.HasNoCommits;
        ApplyStatus(status);
        await FillPendingMessageAsync(cancellationToken);
        UpdateCurrentWorktreeStatus(status);
        UpdateRewriteState();
        if (!_healthChecked)
        {
            _healthChecked = true;
            _ui.Observe(CheckRepositoryHealthAsync(statusWatch.ElapsedMilliseconds), "Repository health check");
        }

        bool IsOutdated() =>
            _disposed || generation < _shownStatusGeneration || (!evenIfNewerRuns && generation != _statusGeneration);
    }

    private void ApplyStatus(RepoStatus status)
    {
        var previousSelection = SelectedChanges;
        BranchName = status.Branch ?? "detached HEAD";
        Upstream = status.Upstream ?? string.Empty;
        IsUpstreamDeleted = DeletedUpstream.Is(_lastRefs, BranchName, Upstream);
        Ahead = status.Ahead;
        Behind = status.Behind;
        var changedFileCount = CountChangedFiles(status.Changes);
        ChangesCount = changedFileCount;
        ChangesSummary = changedFileCount == 1
            ? "1 changed file"
            : $"{changedFileCount} changed files";

        var selectedPath = SelectedChange?.Path;
        var unmergedCount = 0;
        IsApplyingStatus = true;
        try
        {
            var staged = new List<FileChangeItem>();
            var unstaged = new List<FileChangeItem>();
            var unmergedPaths = new List<string>();
            foreach (var change in status.Changes)
            {
                var item = new FileChangeItem(change.Path, change.OldPath, StatusLetter(change.Status), change.IsStaged) { MovedFrom = change.MovedFrom };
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

            // A background refresh mostly finds no change. Then the lists keep their rows.
            if (!staged.SequenceEqual(StagedChanges))
            {
                StagedChanges = new ObservableCollection<FileChangeItem>(staged);
            }

            if (!unstaged.SequenceEqual(UnstagedChanges))
            {
                UnstagedChanges = new ObservableCollection<FileChangeItem>(unstaged);
            }

            UpdateChangeRows(selectedPath);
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
        ShowChangeSelection(previousSelection, selectedPath, reloadWorkingDiff);

        ApplyOperationBanner(status, unmergedCount);

        UpdateCurrentBranchInBranches(status);
        StatusApplied?.Invoke();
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
            _ui.Observe(RebuildSidebarAsync(), "Filter sidebar");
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
        if (_disposed)
        {
            return;
        }

        var generation = ++_worktreesGeneration;
        var worktrees = await Session.ReadWorktreesAsync(cancellationToken);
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
        if (_disposed)
        {
            return false;
        }

        var generation = ++_refsGeneration;
        var snapshot = await Session.ReadRefsSnapshotAsync(cancellationToken);
        if (generation != _refsGeneration)
        {
            return false;
        }

        var changed = ApplyRefSnapshot(snapshot);
        if (changed)
        {
            if (!_bulkInfoRefresh)
            {
                await RebuildSidebarAsync();
            }

            RefsChanged?.Invoke();
        }

        await RefreshStashesAsync(generation, cancellationToken);
        return changed;
    }

    // Test seam (InternalsVisibleTo): runs the refs part with the bulk flag set, as
    // RefreshInfoAsync does, so a test can stage "refs applied, rows deferred" by
    // awaiting this one call instead of racing the whole info refresh. Inert in
    // production: no production caller.
    internal async Task<bool> RefreshRefsInBulkForTestsAsync(CancellationToken cancellationToken = default)
    {
        _bulkInfoRefresh = true;
        try
        {
            return await RefreshRefsAsync(cancellationToken);
        }
        finally
        {
            _bulkInfoRefresh = false;
        }
    }

    /// <summary>Stores a refs reading as the known refs. False when it is the reading already shown.</summary>
    private bool ApplyRefSnapshot(RefSnapshot snapshot)
    {
        if (_refsLoaded && string.Equals(snapshot.RawOutput, _lastRefsOutput, StringComparison.Ordinal))
        {
            return false;
        }

        _lastRefsOutput = snapshot.RawOutput;
        _lastRefs = snapshot.Refs;
        IsUpstreamDeleted = DeletedUpstream.Is(_lastRefs, BranchName, Upstream);
        _refsLoaded = true;
        BuildRefLists(snapshot.Refs);
        ExpandCurrentBranchFolders();
        return true;
    }

    // First open: the history load read the refs already, so the sidebar shows its branches
    // before the first history rows are assigned, instead of waiting for the info refresh
    // behind it. Whichever path applied the refs (this load, or a bulk RefreshRefsAsync
    // that deferred its rebuild), a rebuild that loses the generation race has shown
    // nothing, so rebuild until one built from the loaded refs did show its rows.
    // A later RefreshRefsAsync still applies a newer reading: the raw output then differs.
    private async Task ShowInitialRefsAsync(
        RefSnapshot? snapshot,
        IReadOnlyList<WorktreeInfo> worktrees,
        CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        var applied = false;
        if (!_refsLoaded)
        {
            // A failed refs reading marks nothing loaded: the info refresh applies the next one.
            if (snapshot is null)
            {
                return;
            }

            UpdateBranchWorktreeMap(worktrees);
            applied = ApplyRefSnapshot(snapshot);
        }

        while (!_initialSidebarRowsShown && !_disposed && !cancellationToken.IsCancellationRequested)
        {
            await RebuildSidebarAsync();
        }

        if (applied && !_disposed)
        {
            RefsChanged?.Invoke();
        }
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
        var stashes = await new StashOps(Session.Runner).ListAsync(RepoPath, cancellationToken);
        if (generation != _refsGeneration)
        {
            return;
        }

        Stashes = new ObservableCollection<StashEntry>(stashes);
        StashHeader = $"STASH ({Stashes.Count})";
        StashCount = Stashes.Count;
    }

    private async Task RefreshSubmodulesAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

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
