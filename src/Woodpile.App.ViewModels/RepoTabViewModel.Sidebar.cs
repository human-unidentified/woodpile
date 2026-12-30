using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    public event Action<string>? SidebarFilterChanging;

    public event Action<string>? SidebarFilterApplied;

    internal event Action<Settings.SidebarFolderSettings>? SidebarFoldersChanged;

    [ObservableProperty]
    private bool _branchesAsTree = Settings.UiSettings.DefaultBranchesAsTree;

    [ObservableProperty]
    private bool _filesAsTree = Settings.UiSettings.DefaultFilesAsTree;

    public Settings.SidebarFolderSettings SidebarFolders { get; set; } = new();

    internal void ReportSidebarFolders(Settings.SidebarFolderSettings folders)
    {
        SidebarFolders = folders;
        SidebarFoldersChanged?.Invoke(folders);
    }

    public TreeRowsSource<ITreeRow> Branches { get; } = new();

    public TreeRowsSource<ITreeRow> RemoteBranches { get; } = new();

    public TreeRowsSource<ITreeRow> Tags { get; } = new();

    public IReadOnlyList<BranchItem> AllBranches => _allBranches;

    public IReadOnlyList<(string Name, string Sha)> AllRemoteRefs => _allRemoteRefs;

    public event Action? SidebarRowsChanging;

    public event Action? SidebarRowsChanged;

    public bool HasSidebarRows { get; private set; }

    [ObservableProperty]
    private ObservableCollection<StashItem> _stashes = [];

    // Made at the first use: the object initializer sets SidebarFolders after the constructor.
    private SidebarFolderState FolderState => _folderState ??= new SidebarFolderState(SidebarFolders);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    [NotifyPropertyChangedFor(nameof(ChangesTooltip))]
    [NotifyPropertyChangedFor(nameof(ChangesAccessibleName))]
    private int _changesCount;

    public bool HasChanges => ChangesCount > 0;

    public string ChangesTooltip => SidebarHints.ChangesTooltip(ChangesCount);

    public string ChangesAccessibleName => SidebarHints.ChangesAccessibleName(ChangesCount);

    public string HistoryTooltip => SidebarHints.HistoryTooltip(HistoryCountText);

    public string HistoryAccessibleName => SidebarHints.HistoryAccessibleName(HistoryCountText);

    private string? HistoryCountText =>
        HistorySummary.Length > 0 && char.IsAsciiDigit(HistorySummary[0]) ? HistorySummary : null;

    [ObservableProperty]
    private string _branchesHeader = "LOCAL BRANCHES";

    [ObservableProperty]
    private int _branchesCount;

    [ObservableProperty]
    private string _remotesHeader = "REMOTES";

    [ObservableProperty]
    private int _remotesCount;

    [ObservableProperty]
    private string _tagsHeader = "TAGS";

    [ObservableProperty]
    private int _tagsCount;

    [ObservableProperty]
    private string _stashHeader = "STASH";

    [ObservableProperty]
    private int _stashCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusBranch))]
    private string _branchName = string.Empty;
    public HeadState Head => new(_lastStatus?.Branch);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusBranch))]
    private string _headSha = string.Empty;

    public BranchStatus StatusBranch => BranchStatus.Create(_lastStatus is null ? BranchName : _lastStatus.Branch, HeadSha, Upstream, Ahead, Behind);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpstream))]
    [NotifyPropertyChangedFor(nameof(StatusBranch))]
    [NotifyPropertyChangedFor(nameof(PushAfterCommitText))]
    [NotifyPropertyChangedFor(nameof(CanPushAfterCommit))]
    [NotifyPropertyChangedFor(nameof(PushAfterCommitTip))]
    private string _upstream = string.Empty;

    public bool HasUpstream => !string.IsNullOrEmpty(Upstream);

    public string PushAfterCommitText => $"Push to {Upstream}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPushAfterCommit))]
    [NotifyPropertyChangedFor(nameof(PushAfterCommitTip))]
    private bool _isUpstreamDeleted;

    // A push to an upstream that does not exist creates the branch on the remote.
    public bool CanPushAfterCommit => HasUpstream && !IsUpstreamDeleted;

    public string PushAfterCommitTip => IsUpstreamDeleted
        ? DisabledActionRules.DeletedUpstreamReason(Upstream)
        : "Pushes the current branch to its upstream after a successful commit. If the push fails, the commit stays.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAhead))]
    [NotifyPropertyChangedFor(nameof(CleanPlaceholderSubtitle))]
    [NotifyPropertyChangedFor(nameof(StatusBranch))]
    private int _ahead;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBehind))]
    [NotifyPropertyChangedFor(nameof(StatusBranch))]
    private int _behind;

    public bool HasAhead => Ahead > 0;

    public bool HasBehind => Behind > 0;

    [ObservableProperty]
    private string _changesSummary = "0 changed files";

    private void UpdateSelectedCommitMarks(string? sha)
    {
        for (var i = 0; i < Branches.Count; i++)
        {
            if (Branches.RowAt(i) is not BranchItem branch)
            {
                continue;
            }

            var marked = IsShownCommit(branch.Sha, sha);
            if (branch.CommitMark.IsAtSelectedCommit == marked)
            {
                continue;
            }

            branch.CommitMark.IsAtSelectedCommit = marked;
            branch.NotifyCommitMarkChanged();
        }
    }

    private static string FormatChangesCount(int count) => SidebarHints.ChangesCount(count);

    private static int CountChangedFiles(IReadOnlyList<FileChange> changes)
    {
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in changes)
        {
            paths.Add(change.Path);
        }

        return paths.Count;
    }

    private static string FolderName(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? path : name;
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    partial void OnSidebarFilterChanged(string value)
    {
        _sidebarFilterTimer.Stop();
        _sidebarFilterTimer.Start();
    }

    public async Task FocusBranchAsync(string branchName)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            return;
        }

        var sha = _allBranches
            .FirstOrDefault(branch => string.Equals(branch.Name, branchName, StringComparison.Ordinal))
            ?.Sha;
        if (string.IsNullOrEmpty(sha))
        {
            try
            {
                var refs = await Session.ReadRefsAsync();
                sha = refs
                    .FirstOrDefault(reference => reference.Kind == RefKind.LocalBranch
                        && string.Equals(reference.Name, branchName, StringComparison.Ordinal))
                    ?.TargetSha;
            }
            catch (GitException)
            {
            }
        }

        if (!string.IsNullOrEmpty(sha))
        {
            await SelectCommitByShaAsync(sha);
        }
    }

    public void ToggleSidebarFolder(SidebarFolderRow folder)
    {
        var (rows, section) = SectionOf(folder.Key);
        var index = rows.IndexOfKey(folder.Key);
        if (index < 0)
        {
            return;
        }

        var expand = !folder.IsExpanded;
        if (_appliedFilter.Length > 0)
        {
            if (expand)
            {
                _collapsedWhileFiltering.Remove(folder.Key);
            }
            else
            {
                _collapsedWhileFiltering.Add(folder.Key);
            }
        }
        else if (FolderState.Set(folder.Key, expand))
        {
            SaveFolderState();
        }

        folder.IsExpanded = expand;
        folder.ContainsCurrent = !expand && section == RefTreeSection.Heads && ContainsCurrentBranch(folder);
        var rebuild = _sidebarBuildPending;
        if (!expand)
        {
            rows.RemoveRange(index + 1, rows.CountBelow(index));
        }
        else if (!InsertFolderRows(rows, section, index, folder))
        {
            rebuild = true;
        }

        if (rebuild)
        {
            _ui.Observe(RebuildSidebarAsync(), "Filter sidebar");
        }
    }

    /// <summary>Whether this folder and every folder inside it are open, and whether all of them are closed.</summary>
    public (bool AllExpanded, bool AllCollapsed) SidebarFolderExpansion(SidebarFolderRow folder)
    {
        var allExpanded = true;
        var allCollapsed = true;
        foreach (var key in FolderKeysUnder(folder, SectionOf(folder.Key).Section))
        {
            var expanded = _appliedFilter.Length > 0
                ? !_collapsedWhileFiltering.Contains(key)
                : FolderState.IsExpanded(key);
            allExpanded &= expanded;
            allCollapsed &= !expanded;
        }

        return (allExpanded, allCollapsed);
    }

    // At most one Remove and one Add event, however many folders change.
    public void SetSidebarFolderTree(SidebarFolderRow folder, bool expanded)
    {
        var (rows, section) = SectionOf(folder.Key);
        var index = rows.IndexOfKey(folder.Key);
        if (index < 0 || rows.RowAt(index) is not SidebarFolderRow row)
        {
            return;
        }

        var keys = FolderKeysUnder(row, section);
        if (_appliedFilter.Length > 0)
        {
            if (expanded)
            {
                _collapsedWhileFiltering.ExceptWith(keys);
            }
            else
            {
                _collapsedWhileFiltering.UnionWith(keys);
            }
        }
        else if (FolderState.SetAll(keys, expanded))
        {
            SaveFolderState();
        }

        row.IsExpanded = expanded;
        row.ContainsCurrent = !expanded && section == RefTreeSection.Heads && ContainsCurrentBranch(row);
        var rebuild = _sidebarBuildPending;
        rows.RemoveRange(index + 1, rows.CountBelow(index));
        if (expanded && !InsertFolderRows(rows, section, index, row))
        {
            rebuild = true;
        }

        if (rebuild)
        {
            _ui.Observe(RebuildSidebarAsync(), "Filter sidebar");
        }
    }

    private bool InsertFolderRows(TreeRowsSource<ITreeRow> rows, RefTreeSection section, int index, SidebarFolderRow folder)
    {
        var inside = BuildSection(TakeSidebarSnapshot(), section, folder.FullName + "/").Rows;
        var start = inside.FindIndex(row => string.Equals(row.Key, folder.Key, StringComparison.Ordinal));
        if (start < 0)
        {
            return false;
        }

        rows.InsertRange(index + 1, inside.GetRange(start + 1, inside.Count - start - 1));
        return true;
    }

    // Under a filter, only the folders with a match count: the others have no row.
    private IReadOnlyList<string> FolderKeysUnder(SidebarFolderRow folder, RefTreeSection section)
    {
        var names = section switch
        {
            RefTreeSection.Heads => _allBranches.Select(branch => branch.Name),
            RefTreeSection.Remotes => _allRemoteRefs.Select(pair => pair.Name),
            _ => _allTags.Select(pair => pair.Name),
        };
        if (_appliedFilter.Length > 0)
        {
            names = names.Where(name => name.Contains(_appliedFilter, StringComparison.OrdinalIgnoreCase));
        }

        return RefTreeBuilder.FolderKeysUnder(names, section, folder.FullName);
    }

    partial void OnBranchesAsTreeChanged(bool value)
    {
        if (_refsLoaded)
        {
            _ui.Observe(RebuildSidebarAsync(), "Filter sidebar");
        }
    }

    private async Task RebuildSidebarAsync()
    {
        _sidebarFilterTimer.Stop();
        var snapshot = TakeSidebarSnapshot();
        var refsLoaded = _refsLoaded;
        var generation = ++_sidebarGeneration;
        _sidebarBuildPending = true;
        SidebarSection branches;
        SidebarSection remotes;
        SidebarSection tags;
        try
        {
            (branches, remotes, tags) = await Task.Run(() => (
                BuildSection(snapshot, RefTreeSection.Heads),
                BuildSection(snapshot, RefTreeSection.Remotes),
                BuildSection(snapshot, RefTreeSection.Tags)));
        }
        finally
        {
            if (generation == _sidebarGeneration)
            {
                _sidebarBuildPending = false;
            }
        }

        if (_disposed || generation != _sidebarGeneration)
        {
            return;
        }

        // Before the rows change: after it, the place and the selection of the old rows are gone.
        // ShowRows sends SidebarRowsChanging only when a row changes, so a filter that hides no row needs this event too.
        var filterChanged = !string.Equals(snapshot.Filter, _appliedFilter, StringComparison.Ordinal);
        if (filterChanged)
        {
            SidebarFilterChanging?.Invoke(snapshot.Filter);
        }

        ShowRows((Branches, branches.Rows), (RemoteBranches, remotes.Rows), (Tags, tags.Rows));

        BranchesHeader = $"LOCAL BRANCHES ({branches.Matched})";
        BranchesCount = branches.Matched;
        RemotesHeader = $"REMOTES ({remotes.Matched})";
        RemotesCount = remotes.Matched;
        TagsHeader = $"TAGS ({tags.Matched})";
        TagsCount = tags.Matched;
        UpdateSelectedCommitMarks(CommitDetails.SelectedCommit?.Sha);
        HasSidebarRows = true;
        if (refsLoaded)
        {
            _initialSidebarRowsShown = true;
        }
        if (filterChanged)
        {
            _appliedFilter = snapshot.Filter;
            SidebarFilterApplied?.Invoke(snapshot.Filter);
        }
    }

    private void ShowRows(params (TreeRowsSource<ITreeRow> Source, List<ITreeRow> Rows)[] sections)
    {
        var changed = sections.Where(section => !SameRows(section.Source, section.Rows)).ToList();
        if (changed.Count == 0)
        {
            return;
        }

        SidebarRowsChanging?.Invoke();
        foreach (var (source, rows) in changed)
        {
            source.Replace(rows);
        }

        SidebarRowsChanged?.Invoke();
    }

    private static bool SameRows(TreeRowsSource<ITreeRow> current, List<ITreeRow> rows)
    {
        if (current.Count != rows.Count)
        {
            return false;
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var same = current.RowAt(i) is SidebarFolderRow old && rows[i] is SidebarFolderRow folder
                ? old.Key == folder.Key
                    && old.Depth == folder.Depth
                    && old.IsExpanded == folder.IsExpanded
                    && old.ContainsCurrent == folder.ContainsCurrent
                : current.RowAt(i).Equals(rows[i]);
            if (!same)
            {
                return false;
            }
        }

        return true;
    }

    private SidebarSnapshot TakeSidebarSnapshot()
    {
        var filter = SidebarFilter.Trim();
        if (!string.Equals(filter, _collapsedFilter, StringComparison.Ordinal))
        {
            _collapsedWhileFiltering.Clear();
            _collapsedFilter = filter;
        }

        return new SidebarSnapshot(
            [.. _allBranches],
            [.. _allRemoteRefs],
            [.. _allTags],
            WorktreeList.CaptureBranchWorktrees(),
            FolderState.Clone(),
            new HashSet<string>(_collapsedWhileFiltering, StringComparer.Ordinal),
            filter,
            BranchesAsTree,
            CommitDetails.SelectedCommit?.Sha);
    }

    // Runs off the UI thread: it reads the snapshot only. A folder path limits the rows to that folder.
    private static SidebarSection BuildSection(SidebarSnapshot snapshot, RefTreeSection section, string folderPrefix = "")
    {
        bool Wanted(string name) => name.StartsWith(folderPrefix, StringComparison.Ordinal);

        var current = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, BranchItem>? branches = null;
        Dictionary<string, string>? shas = null;
        IEnumerable<string> names;
        if (section == RefTreeSection.Heads)
        {
            branches = snapshot.Branches.Where(branch => Wanted(branch.Name)).ToDictionary(branch => branch.Name, StringComparer.Ordinal);
            current.UnionWith(branches.Values.Where(branch => branch.IsCurrent).Select(branch => branch.Name));
            names = branches.Keys;
        }
        else
        {
            shas = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, sha) in section == RefTreeSection.Remotes ? snapshot.Remotes : snapshot.Tags)
            {
                if (Wanted(name))
                {
                    shas[name] = sha;
                }
            }

            names = shas.Keys;
        }

        var tree = RefTreeBuilder.Build(
            names,
            section,
            section != RefTreeSection.Heads || snapshot.BranchesAsTree,
            snapshot.Filter,
            current,
            snapshot.Folders.Saved,
            snapshot.CollapsedWhileFiltering);
        var matched = snapshot.Filter.Length == 0
            ? names.Count()
            : names.Count(name => name.Contains(snapshot.Filter, StringComparison.OrdinalIgnoreCase));
        var rows = new List<ITreeRow>(tree.Count);
        foreach (var row in tree)
        {
            if (row.Kind == RefTreeRowKind.Folder)
            {
                rows.Add(new SidebarFolderRow(row.FolderKey!, row.Label, row.Depth, row.IsExpanded, row.ContainsCurrent));
            }
            else if (branches is not null)
            {
                var branch = branches[row.FullName!];
                var worktreePath = snapshot.Worktrees.GetValueOrDefault(branch.Name);
                rows.Add(branch with
                {
                    DisplayLabel = row.Label,
                    Depth = row.Depth,
                    WorktreePath = worktreePath,
                    WorktreeTooltip = worktreePath is null ? null : $"Checked out in worktree: {worktreePath}",
                    CommitMark = new(IsShownCommit(branch.Sha, snapshot.SelectedSha)),
                });
            }
            else
            {
                var kind = section == RefTreeSection.Tags ? SidebarRefKind.Tag : SidebarRefKind.RemoteBranch;
                rows.Add(new SidebarRefItem(row.Label, shas![row.FullName!], row.FullName!, row.Depth, kind));
            }
        }

        return new SidebarSection(rows, matched);
    }

    private static bool IsShownCommit(string sha, string? shownSha) =>
        !string.IsNullOrEmpty(sha) && string.Equals(sha, shownSha, StringComparison.OrdinalIgnoreCase);

    private bool ContainsCurrentBranch(SidebarFolderRow folder)
    {
        var prefix = folder.FullName + "/";
        return _allBranches.Any(branch => branch.IsCurrent
            && branch.Name.StartsWith(prefix, StringComparison.Ordinal)
            && branch.Name.Contains(_appliedFilter, StringComparison.OrdinalIgnoreCase));
    }

    private (TreeRowsSource<ITreeRow> Rows, RefTreeSection Section) SectionOf(string folderKey) =>
        folderKey.StartsWith("heads/", StringComparison.Ordinal) ? (Branches, RefTreeSection.Heads)
        : folderKey.StartsWith("remotes/", StringComparison.Ordinal) ? (RemoteBranches, RefTreeSection.Remotes)
        : (Tags, RefTreeSection.Tags);

    // Returns true when folders opened, so the rows must be built again.
    private bool ExpandCurrentBranchFolders()
    {
        var current = _lastStatus?.Branch;
        if (!_refsLoaded || string.IsNullOrEmpty(current))
        {
            return false;
        }

        var previous = _lastCurrentBranch;
        _lastCurrentBranch = current;
        if (previous is null || string.Equals(previous, current, StringComparison.Ordinal))
        {
            return false;
        }

        var opened = false;
        foreach (var key in RefTreeBuilder.FolderKeysOf(current, RefTreeSection.Heads))
        {
            opened |= _collapsedWhileFiltering.Remove(key);
        }

        if (FolderState.ExpandFoldersOf(current, RefTreeSection.Heads))
        {
            SaveFolderState();
            opened = true;
        }

        return opened;
    }

    // Only call this after the refs are loaded: before that, every saved folder looks unknown.
    private void SaveFolderState()
    {
        var existing = new HashSet<string>(StringComparer.Ordinal);
        void Add(IEnumerable<string> names, RefTreeSection section)
        {
            foreach (var name in names)
            {
                existing.UnionWith(RefTreeBuilder.FolderKeysOf(name, section));
            }
        }

        Add(_allBranches.Select(branch => branch.Name), RefTreeSection.Heads);
        Add(_allRemoteRefs.Select(pair => pair.Name), RefTreeSection.Remotes);
        Add(_allTags.Select(pair => pair.Name), RefTreeSection.Tags);
        FolderState.Prune(existing);
        ReportSidebarFolders(FolderState.ToSettings());
    }

    private sealed record SidebarSnapshot(
        BranchItem[] Branches,
        (string Name, string Sha)[] Remotes,
        (string Name, string Sha)[] Tags,
        Dictionary<string, string> Worktrees,
        SidebarFolderState Folders,
        HashSet<string> CollapsedWhileFiltering,
        string Filter,
        bool BranchesAsTree,
        string? SelectedSha);

    private sealed record SidebarSection(List<ITreeRow> Rows, int Matched);
}
