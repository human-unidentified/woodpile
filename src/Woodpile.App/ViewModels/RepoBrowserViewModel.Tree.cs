using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public sealed partial class RepoBrowserViewModel
{
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private readonly Dictionary<RepoTreeRow, CancellationTokenSource> _expanding = [];
    private RepoTreeRow? _selectedRow;
    private string _selectedPath = string.Empty;
    private string _treeHint = string.Empty;

    public RepoTreeRowsSource Rows { get; } = new();

    public RepoTreeRow? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (!SetField(ref _selectedRow, value))
            {
                return;
            }

            if (value is not null)
            {
                _selectedPath = value.Path;
            }

            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(SelectedTitle));
            OnPropertyChanged(nameof(SelectedDetails));
        }
    }

    public bool HasSelection => _selectedRow is not null;

    public string SelectedTitle => _selectedRow?.Name ?? string.Empty;

    public string SelectedDetails => _selectedRow?.Details ?? string.Empty;

    public string TreeHint
    {
        get => _treeHint;
        private set
        {
            if (SetField(ref _treeHint, value))
            {
                OnPropertyChanged(nameof(HasTreeHint));
            }
        }
    }

    public bool HasTreeHint => _treeHint.Length > 0;

    public Task ToggleAsync(RepoTreeRow row)
    {
        if (!row.IsFolder)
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
        if (_disposed || !row.IsFolder || row.IsExpanded || _expanding.ContainsKey(row))
        {
            return;
        }

        var generation = _generation;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _expanding[row] = source;
        row.IsLoading = true;
        try
        {
            var children = new List<RepoTreeRow>();
            await AppendChildrenAsync(row.Oid, row.Oid, row.Path, row.Depth + 1, children, source.Token);
            if (generation != _generation)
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
                Banner = _describeError("Could not read this folder.", exception);
            }
        }
        finally
        {
            _expanding.Remove(row);
            row.IsLoading = false;
        }
    }

    public void Collapse(RepoTreeRow row)
    {
        if (!row.IsFolder || !row.IsExpanded)
        {
            return;
        }

        var index = Rows.IndexOf(row);
        if (index < 0)
        {
            return;
        }

        var end = index + 1;
        while (end < Rows.Count && Rows.RowAt(end).Depth > row.Depth)
        {
            end++;
        }

        if (_selectedRow is { } selected)
        {
            var selectedIndex = Rows.IndexOf(selected);
            if (selectedIndex > index && selectedIndex < end)
            {
                SelectedRow = row;
            }
        }

        row.IsExpanded = false;
        _expanded.Remove(row.Path);
        Rows.RemoveRange(index + 1, end - index - 1);
    }

    /// <summary>Right arrow: expand a folder, or move to its first child when it is open.</summary>
    public async Task ExpandOrDescendAsync(RepoTreeRow row)
    {
        if (!row.IsFolder)
        {
            return;
        }

        if (!row.IsExpanded)
        {
            await ExpandAsync(row);
            return;
        }

        var index = Rows.IndexOf(row);
        if (index >= 0 && index + 1 < Rows.Count && Rows.RowAt(index + 1).Depth == row.Depth + 1)
        {
            SelectedRow = Rows.RowAt(index + 1);
        }
    }

    /// <summary>Left arrow: collapse an open folder, or move to the parent folder.</summary>
    public void CollapseOrAscend(RepoTreeRow row)
    {
        if (row.IsFolder && row.IsExpanded)
        {
            Collapse(row);
            return;
        }

        var index = Rows.IndexOf(row);
        for (var i = index - 1; i >= 0; i--)
        {
            if (Rows.RowAt(i).Depth < row.Depth)
            {
                SelectedRow = Rows.RowAt(i);
                return;
            }
        }
    }

    private async Task AppendChildrenAsync(
        string key,
        string treeish,
        string parentPath,
        int depth,
        List<RepoTreeRow> output,
        CancellationToken cancellationToken)
    {
        var entries = await LoadEntriesAsync(key, treeish, cancellationToken);
        foreach (var entry in entries)
        {
            var path = parentPath.Length == 0 ? entry.Name : $"{parentPath}/{entry.Name}";
            var row = new RepoTreeRow(entry, path, depth);
            output.Add(row);
            if (entry.Kind == TreeEntryKind.Tree && _expanded.Contains(path))
            {
                row.IsExpanded = true;
                await AppendChildrenAsync(entry.Oid, entry.Oid, path, depth + 1, output, cancellationToken);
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

        var listed = await _ops.ListAsync(_session.RepoPath, treeish, cancellationToken);
        var sorted = listed
            .OrderBy(entry => entry.Kind == TreeEntryKind.Tree ? 0 : 1)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Name, StringComparer.Ordinal)
            .ToArray();
        _cache.Set(key, sorted);
        return sorted;
    }

    private static string RootTreeish(string commit) => $"{commit}^{{tree}}";

    private void ReplaceRows(List<RepoTreeRow> rows)
    {
        var selected = FindNearestRow(rows, _selectedPath);
        Rows.Replace(rows);
        SelectedRow = selected;
        UpdateTreeHint(isLoading: false);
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
            if (byPath.TryGetValue(candidate, out var found))
            {
                return found;
            }

            var slash = candidate.LastIndexOf('/');
            candidate = slash < 0 ? string.Empty : candidate[..slash];
        }

        return null;
    }

    private void UpdateTreeHint(bool isLoading)
    {
        TreeHint = isLoading
            ? "Reading files…"
            : IsAvailable && Rows.Count == 0 && CommitSha.Length > 0 ? "This ref has no files." : string.Empty;
    }

    private void CancelExpansions()
    {
        foreach (var source in _expanding.Values)
        {
            try
            {
                source.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private void ReleaseTree()
    {
        _expanding.Clear();
        _expanded.Clear();
        _selectedRow = null;
        Rows.Release();
    }
}
