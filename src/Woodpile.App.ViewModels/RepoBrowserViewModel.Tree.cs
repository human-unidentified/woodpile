using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public sealed partial class RepoBrowserViewModel
{
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private readonly Dictionary<RepoTreeRow, Expansion> _expanding = [];
    private RepoTreeRow? _selectedRow;
    private string _selectedPath = string.Empty;
    private bool _selectedPathIsFolder;
    private bool _isRootSelected = true;
    private int _selectionVersion;
    private int _navigationVersion;
    private int _detailMode;
    private string _treeHint = string.Empty;
    private bool _bannerFromSelection;

    public TreeRowsSource<RepoTreeRow> Rows { get; } = new();

    public RepoTreeRow? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (_disposed || _publishing || (value is not null && Rows.IndexOf(value) < 0))
            {
                return;
            }

            if (value is not null)
            {
                ClearSelectionBanner();
            }

            if (ReferenceEquals(_selectedRow, value) && (value is null || !_isRootSelected))
            {
                return;
            }

            _selectedRow = value;
            ++_selectionVersion;
            if (value is not null)
            {
                _selectedPath = value.Path;
                _selectedPathIsFolder = value.IsFolder;
                _isRootSelected = false;
            }
            else
            {
                _selectedPath = string.Empty;
                _selectedPathIsFolder = false;
            }

            if (!CanBlame && _detailMode == 2)
            {
                _detailMode = 0;
                NotifyDetailMode();
            }

            OnPropertyChanged(nameof(SelectedRow));
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(IsRootSelected));
            OnPropertyChanged(nameof(SelectedTitle));
            OnPropertyChanged(nameof(SelectedDetails));
            OnPropertyChanged(nameof(Breadcrumbs));
            OnPropertyChanged(nameof(CurrentSelection));
            OnPropertyChanged(nameof(CanBlame));
            OnViewStateChanged(RepoBrowserHistoryChange.ContextChanged, restore: null);
        }
    }

    public bool HasSelection => _isRootSelected || _selectedRow is not null;

    public bool IsRootSelected => _isRootSelected;

    public void SelectRoot()
    {
        if (_disposed || _publishing)
        {
            return;
        }

        ClearSelectionBanner();
        if (_isRootSelected)
        {
            return;
        }

        _selectedRow = null;
        ++_selectionVersion;
        _selectedPath = string.Empty;
        _isRootSelected = true;
        if (_detailMode == 2)
        {
            _detailMode = 0;
            NotifyDetailMode();
        }
        OnPropertyChanged(nameof(SelectedRow));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(IsRootSelected));
        OnPropertyChanged(nameof(SelectedTitle));
        OnPropertyChanged(nameof(SelectedDetails));
        OnPropertyChanged(nameof(Breadcrumbs));
        OnPropertyChanged(nameof(CurrentSelection));
        OnPropertyChanged(nameof(CanBlame));
        OnViewStateChanged(RepoBrowserHistoryChange.ContextChanged, restore: null);
    }

    public IReadOnlyList<RepoBreadcrumb> Breadcrumbs
    {
        get
        {
            var result = new List<RepoBreadcrumb> { new(_repoName, string.Empty) };
            var parent = string.Empty;
            var segments = _selectedRow?.Path.Split('/') ?? [];
            for (var i = 0; i < segments.Length; i++)
            {
                parent = parent.Length == 0 ? segments[i] : $"{parent}/{segments[i]}";
                result.Add(new RepoBreadcrumb(segments[i], parent));
            }

            return result;
        }
    }

    public void SelectBreadcrumb(string path)
    {
        if (_disposed || _publishing)
        {
            return;
        }

        if (path.Length == 0)
        {
            SelectRoot();
            return;
        }

        var index = Rows.IndexOfKey(path);
        if (index >= 0)
        {
            SelectedRow = Rows.RowAt(index);
        }
    }

    public string SelectedTitle => _isRootSelected ? _repoName : _selectedRow?.Name ?? string.Empty;

    public string SelectedDetails => _isRootSelected ? "Repository root" : _selectedRow?.Details ?? string.Empty;

    public string? SelectedPath => _isRootSelected ? string.Empty : _selectedRow?.Path;

    public TreeEntryKind? SelectedKind => _selectedRow?.Kind;

    public bool CanBlame => _isAvailable && _selectedRow?.Kind == TreeEntryKind.Blob;

    public int DetailMode
    {
        get => _detailMode;
        set
        {
            if (_disposed || _publishing || value is < 0 or > 2 || (value == 2 && !CanBlame))
            {
                return;
            }

            if (_detailMode != value)
            {
                _detailMode = value;
                NotifyDetailMode();
                OnViewStateChanged(RepoBrowserHistoryChange.ModeChanged, restore: null);
            }
        }
    }

    public bool IsContentsMode => _detailMode == 0;

    public bool IsHistoryMode => _detailMode == 1;

    public bool IsBlameMode => _detailMode == 2;

    private void NotifyDetailMode()
    {
        OnPropertyChanged(nameof(DetailMode));
        OnPropertyChanged(nameof(IsContentsMode));
        OnPropertyChanged(nameof(IsHistoryMode));
        OnPropertyChanged(nameof(IsBlameMode));
    }

    public BrowserSelectionSnapshot? CurrentSelection =>
        IsAvailable && CommitSha.Length > 0 && SelectedPath is { } path
            ? new BrowserSelectionSnapshot(_session.RepoPath, CommitSha, path,
                _selectedRow?.Kind ?? TreeEntryKind.Tree, _generation)
            : null;

    public async Task SelectPathAsync(string path, TreeEntryKind? expectedKind = null)
    {
        if (_disposed)
        {
            return;
        }

        var navigation = ++_navigationVersion;
        var selection = _selectionVersion;
        var generation = _generation;
        if (_loadFinished is { } loading)
        {
            await loading.Task;
            if (_disposed || generation != _generation || selection != _selectionVersion ||
                navigation != _navigationVersion)
            {
                return;
            }
        }

        if (_publishing)
        {
            return;
        }

        if (path.Length == 0)
        {
            SelectRoot();
            return;
        }

        RepoTreeRow? nearestFolder = null;
        var parts = path.Split('/');
        var candidate = string.Empty;
        for (var i = 0; i < parts.Length; i++)
        {
            candidate = candidate.Length == 0 ? parts[i] : $"{candidate}/{parts[i]}";
            var index = Rows.IndexOfKey(candidate);
            if (index < 0)
            {
                break;
            }

            var row = Rows.RowAt(index);
            if (i == parts.Length - 1)
            {
                if (expectedKind != TreeEntryKind.Tree || row.IsFolder)
                {
                    SelectedRow = row;
                    return;
                }

                break;
            }

            if (!row.IsFolder)
            {
                break;
            }

            nearestFolder = row;
            if (!row.IsExpanded)
            {
                await ExpandAsync(row);
                if (_disposed || generation != _generation || selection != _selectionVersion ||
                    navigation != _navigationVersion)
                {
                    return;
                }
            }
        }

        if (nearestFolder is null)
        {
            SelectRoot();
        }
        else
        {
            SelectedRow = nearestFolder;
        }

        SetSelectionBanner($"{path} does not exist at {RefText} ({ShortSha}).");
    }

    private void SetSelectionBanner(string message)
    {
        Banner = message;
        _bannerFromSelection = _banner.Length > 0;
    }

    private void ClearSelectionBanner()
    {
        if (_bannerFromSelection)
        {
            Banner = string.Empty;
        }
    }

    public string TreeHint => _treeHint;

    public bool HasTreeHint => _treeHint.Length > 0;

    public Task ToggleAsync(RepoTreeRow row)
    {
        if (_disposed || _publishing || !row.IsFolder)
        {
            return Task.CompletedTask;
        }

        if (row.IsExpanded)
        {
            Collapse(row);
            return Task.CompletedTask;
        }

        return ExpandAsync(row);
    }

    public async Task ExpandAsync(RepoTreeRow row)
    {
        if (_disposed || _publishing || !row.IsFolder || row.IsExpanded)
        {
            return;
        }

        if (_expanding.TryGetValue(row, out var existing))
        {
            await existing.Completion.Task;
            return;
        }

        var generation = _generation;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var expansion = new Expansion(source, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        _expanding[row] = expansion;
        row.IsLoading = true;
        try
        {
            var children = new List<RepoTreeRow>();
            await AppendChildrenAsync(row.Oid, row.Oid, row.Path, row.Depth + 1, children,
                new HashSet<string>(_expanded, StringComparer.Ordinal), source.Token);
            if (_disposed || source.IsCancellationRequested || generation != _generation)
            {
                return;
            }

            var index = Rows.IndexOf(row);
            if (index < 0)
            {
                return;
            }

            row.IsExpanded = true;
            _expanded.Add(row.Path);
            Rows.InsertRange(index + 1, children);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            if (generation == _generation)
            {
                SetSelectionBanner(_describeError("Could not read this folder.", exception));
            }
        }
        finally
        {
            _expanding.Remove(row);
            row.IsLoading = false;
            expansion.Completion.TrySetResult();
        }
    }

    public void Collapse(RepoTreeRow row)
    {
        if (_disposed || _publishing || !row.IsFolder || !row.IsExpanded)
        {
            return;
        }

        var index = Rows.IndexOf(row);
        if (index < 0)
        {
            return;
        }

        var hidden = Rows.CountBelow(index);
        if (_selectedRow is { } selected)
        {
            var selectedIndex = Rows.IndexOf(selected);
            if (selectedIndex > index && selectedIndex <= index + hidden)
            {
                SelectedRow = row;
            }
        }

        row.IsExpanded = false;
        _expanded.Remove(row.Path);
        Rows.RemoveRange(index + 1, hidden);
    }

    private async Task AppendChildrenAsync(
        string key,
        string treeish,
        string parentPath,
        int depth,
        List<RepoTreeRow> output,
        HashSet<string> expanded,
        CancellationToken cancellationToken)
    {
        var entries = await LoadEntriesAsync(key, treeish, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var entry in entries)
        {
            var path = parentPath.Length == 0 ? entry.Name : $"{parentPath}/{entry.Name}";
            var row = new RepoTreeRow(entry, path, depth);
            output.Add(row);
            if (entry.Kind == TreeEntryKind.Tree && expanded.Contains(path))
            {
                row.IsExpanded = true;
                await AppendChildrenAsync(entry.Oid, entry.Oid, path, depth + 1, output, expanded, cancellationToken);
            }
        }
    }

    private async Task<IReadOnlyList<TreeEntry>> LoadEntriesAsync(
        string key,
        string treeish,
        CancellationToken cancellationToken)
    {
        if (_cache.TryGet(key, out var cached))
        {
            return cached;
        }

        var listed = await _list(treeish, cancellationToken).WaitAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var sorted = listed
            .OrderBy(entry => entry.Kind == TreeEntryKind.Tree ? 0 : 1)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Name, StringComparer.Ordinal)
            .ToArray();
        _cache.Set(key, sorted);
        return sorted;
    }

    private static string RootTreeish(string commit) => $"{commit}^{{tree}}";

    private void PrepareRows(List<RepoTreeRow> rows)
    {
        var oldPath = _selectedPath;
        _selectedRow = _isAvailable ? FindNearestRow(rows, oldPath) : null;
        if (_selectedRow is { } found && _selectedPathIsFolder && !found.IsFolder && found.Path == oldPath)
        {
            var slash = oldPath.LastIndexOf('/');
            _selectedRow = slash < 0 ? null : FindNearestRow(rows, oldPath[..slash]);
        }

        if (_isAvailable && oldPath.Length > 0 && _selectedRow?.Path != oldPath)
        {
            _banner = $"{oldPath} does not exist at {RefText} ({ShortSha}).";
            _bannerFromSelection = true;
            _isRootSelected = _selectedRow is null;
        }

        if (_selectedRow is not null)
        {
            _selectedPath = _selectedRow.Path;
            _selectedPathIsFolder = _selectedRow.IsFolder;
        }
        else if (_isAvailable && _isRootSelected)
        {
            _selectedPath = string.Empty;
        }

        if (!CanBlame && _detailMode == 2)
        {
            _detailMode = 0;
        }

        _treeHint = _isAvailable && rows.Count == 0
            ? _commitSha.Length == 0 ? "This repository has no commits." : "This ref has no files."
            : string.Empty;
        Rows.ReplaceSilently(rows);
    }

    private static RepoTreeRow? FindNearestRow(List<RepoTreeRow> rows, string path)
    {
        if (path.Length == 0)
        {
            return null;
        }

        var byPath = new Dictionary<string, RepoTreeRow>(rows.Count, StringComparer.Ordinal);
        foreach (var row in rows)
        {
            byPath[row.Path] = row;
        }

        var candidate = path;
        while (candidate.Length > 0)
        {
            if (byPath.TryGetValue(candidate, out var found) && (candidate == path || found.IsFolder))
            {
                return found;
            }

            var slash = candidate.LastIndexOf('/');
            candidate = slash < 0 ? string.Empty : candidate[..slash];
        }

        return null;
    }

    private void CancelExpansions()
    {
        foreach (var expansion in _expanding.Values.ToArray())
        {
            try
            {
                expansion.Source.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private sealed record Expansion(CancellationTokenSource Source, TaskCompletionSource Completion);

    private void ReleaseTree()
    {
        _expanding.Clear();
        _expanded.Clear();
        _selectedRow = null;
        Rows.Release();
    }
}
