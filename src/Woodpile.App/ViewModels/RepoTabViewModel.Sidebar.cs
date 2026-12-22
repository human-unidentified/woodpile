using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    public event Action? SidebarFilterApplied;

    internal event Action<Settings.SidebarFolderSettings>? SidebarFoldersChanged;

    [ObservableProperty]
    private bool _branchesAsTree = true;

    [ObservableProperty]
    private bool _filesAsTree = true;

    public Settings.SidebarFolderSettings SidebarFolders { get; set; } = new();

    internal void ReportSidebarFolders(Settings.SidebarFolderSettings folders)
    {
        SidebarFolders = folders;
        SidebarFoldersChanged?.Invoke(folders);
    }

    [ObservableProperty]
    private ObservableCollection<BranchItem> _branches = [];

    [ObservableProperty]
    private ObservableCollection<SidebarRefItem> _remoteBranches = [];

    [ObservableProperty]
    private ObservableCollection<SidebarRefItem> _tags = [];

    [ObservableProperty]
    private ObservableCollection<StashEntry> _stashes = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    private int _changesCount;

    public bool HasChanges => ChangesCount > 0;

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
    private string _branchName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpstream))]
    [NotifyPropertyChangedFor(nameof(PushAfterCommitText))]
    private string _upstream = string.Empty;

    public bool HasUpstream => !string.IsNullOrEmpty(Upstream);

    public string PushAfterCommitText => $"Push to {Upstream}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAhead))]
    [NotifyPropertyChangedFor(nameof(CleanPlaceholderSubtitle))]
    private int _ahead;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBehind))]
    private int _behind;

    public bool HasAhead => Ahead > 0;

    public bool HasBehind => Behind > 0;

    [ObservableProperty]
    private string _changesSummary = "0 changed files";

    private void UpdateBranchSelection(string? sha)
    {
        for (var i = 0; i < Branches.Count; i++)
        {
            var branch = Branches[i];
            var isSelected = !string.IsNullOrEmpty(branch.Sha)
                && string.Equals(branch.Sha, sha, StringComparison.OrdinalIgnoreCase);
            if (branch.IsSelected != isSelected)
            {
                Branches[i] = branch with { IsSelected = isSelected };
            }
        }
    }

    private static string FormatChangesCount(int count) => count switch
    {
        0 => "0 changes",
        1 => "1 change",
        _ => $"{count} changes",
    };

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

    public void ToggleBranchGroup(string fullPath) => ToggleGroup(_collapsedBranchGroups, fullPath);

    public void ToggleRemoteGroup(string fullPath) => ToggleGroup(_collapsedRemoteGroups, fullPath);

    public void ToggleTagGroup(string fullPath) => ToggleGroup(_collapsedTagGroups, fullPath);

    private void ToggleGroup(HashSet<string> collapsedGroups, string fullPath)
    {
        if (string.IsNullOrEmpty(fullPath) || !string.IsNullOrWhiteSpace(SidebarFilter))
        {
            return;
        }

        if (!collapsedGroups.Add(fullPath))
        {
            collapsedGroups.Remove(fullPath);
        }

        ApplySidebarFilter();
    }

    private void ApplySidebarFilter()
    {
        _sidebarFilterTimer.Stop();
        var filter = SidebarFilter.Trim();
        bool Matches(string name) => filter.Length == 0 || name.Contains(filter, StringComparison.OrdinalIgnoreCase);
        var currentNames = _allBranches.Where(branch => branch.IsCurrent).Select(branch => branch.Name).ToHashSet(StringComparer.Ordinal);
        var branchByName = _allBranches.ToDictionary(branch => branch.Name, StringComparer.Ordinal);
        var branchTree = _allBranches.Count > 15;
        var filteredBranches = _allBranches.Where(branch => Matches(branch.Name)).ToList();
        var none = new HashSet<string>(StringComparer.Ordinal);
        var collapsedBranches = filter.Length == 0 ? _collapsedBranchGroups : none;
        var collapsedRemotes = filter.Length == 0 ? _collapsedRemoteGroups : none;
        var collapsedTags = filter.Length == 0 ? _collapsedTagGroups : none;

        var selectedSha = SelectedCommit?.Sha;
        var branchItems = new List<BranchItem>();
        foreach (var item in BuildTree(filteredBranches.Select(branch => branch.Name), branchTree, collapsedBranches))
        {
            if (item.Name.Length == 0)
            {
                var isExpanded = !collapsedBranches.Contains(item.GroupPath);
                var groupIsCurrent = !isExpanded
                    && currentNames.Any(name => name.StartsWith(item.GroupPath, StringComparison.Ordinal));
                branchItems.Add(new BranchItem(
                    string.Empty,
                    groupIsCurrent,
                    item.Label,
                    Depth: item.Depth,
                    FullPath: item.GroupPath,
                    IsExpanded: isExpanded));
            }
            else
            {
                var isCurrent = currentNames.Contains(item.Name);
                var worktreePath = _branchWorktrees.TryGetValue(item.Name, out var occupiedPath) ? occupiedPath : null;
                var branch = branchByName[item.Name];
                var sha = branch.Sha;
                var upstream = branch.Upstream;
                branchItems.Add(new BranchItem(
                    item.Name,
                    isCurrent,
                    item.Label,
                    worktreePath,
                    worktreePath is null ? null : $"Checked out in worktree: {worktreePath}",
                    sha,
                    item.Depth,
                    !string.IsNullOrEmpty(sha) && string.Equals(sha, selectedSha, StringComparison.OrdinalIgnoreCase),
                    upstream,
                    branch.Ahead,
                    branch.Behind));
            }
        }

        var filteredRemoteRefs = _allRemoteRefs.Where(pair => Matches(pair.Name)).ToList();
        var remoteShas = filteredRemoteRefs.ToDictionary(pair => pair.Name, pair => pair.Sha, StringComparer.Ordinal);
        var remoteItems = new List<SidebarRefItem>();
        foreach (var item in BuildTree(filteredRemoteRefs.Select(pair => pair.Name), forceTree: true, collapsedRemotes))
        {
            var sha = item.Name.Length == 0 ? string.Empty : remoteShas[item.Name];
            remoteItems.Add(new SidebarRefItem(
                item.Label,
                sha,
                item.Name,
                item.Depth,
                item.GroupPath,
                !collapsedRemotes.Contains(item.GroupPath)));
        }

        var filteredTags = _allTags.Where(pair => Matches(pair.Name)).ToList();
        var tagShas = filteredTags.ToDictionary(pair => pair.Name, pair => pair.Sha, StringComparer.Ordinal);
        var tagItems = new List<SidebarRefItem>();
        foreach (var item in BuildTree(filteredTags.Select(pair => pair.Name), forceTree: true, collapsedTags))
        {
            var sha = item.Name.Length == 0 ? string.Empty : tagShas[item.Name];
            tagItems.Add(new SidebarRefItem(
                item.Label,
                sha,
                item.Name,
                item.Depth,
                item.GroupPath,
                !collapsedTags.Contains(item.GroupPath)));
        }

        Branches = new ObservableCollection<BranchItem>(branchItems);
        RemoteBranches = new ObservableCollection<SidebarRefItem>(remoteItems);
        Tags = new ObservableCollection<SidebarRefItem>(tagItems);

        BranchesHeader = $"LOCAL BRANCHES ({filteredBranches.Count})";
        BranchesCount = filteredBranches.Count;
        RemotesHeader = $"REMOTES ({filteredRemoteRefs.Count})";
        RemotesCount = filteredRemoteRefs.Count;
        TagsHeader = $"TAGS ({filteredTags.Count})";
        TagsCount = filteredTags.Count;
        if (!string.Equals(filter, _appliedFilter, StringComparison.Ordinal))
        {
            _appliedFilter = filter;
            SidebarFilterApplied?.Invoke();
        }
    }

    private static List<(string Label, string Name, int Depth, string GroupPath)> BuildTree(
        IEnumerable<string> names,
        bool forceTree,
        HashSet<string> collapsedGroups)
    {
        var list = names.ToList();
        if (!forceTree && list.Count <= 15)
        {
            return list.Select(name => (name, name, 0, string.Empty)).ToList();
        }

        var result = new List<(string Label, string Name, int Depth, string GroupPath)>();
        var seenFolders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in list)
        {
            var parts = name.Split('/');
            var prefix = string.Empty;
            var hidden = false;
            for (var depth = 0; depth < parts.Length - 1; depth++)
            {
                prefix = depth == 0 ? parts[depth] : prefix + "/" + parts[depth];
                var groupPath = prefix + "/";
                if (collapsedGroups.Contains(groupPath))
                {
                    hidden = true;
                }

                if (seenFolders.Add(prefix) && !hidden)
                {
                    result.Add((parts[depth] + "/", string.Empty, depth, groupPath));
                }
            }

            if (!hidden)
            {
                result.Add((parts[^1], name, parts.Length - 1, string.Empty));
            }
        }

        return result;
    }
}
