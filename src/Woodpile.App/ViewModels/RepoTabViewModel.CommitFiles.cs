using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    private readonly HashSet<string> _collapsedCommitFolders = new(StringComparer.Ordinal);
    private string? _commitFoldersKey;
    private CommitFileTree? _commitTree;
    private IReadOnlyList<CommitFileItem> _selectedCommitFiles = [];

    [ObservableProperty]
    private TreeRowsSource<ITreeRow>? _commitFileRows;

    /// <summary>The window must show <see cref="SelectedCommitRows"/> as the selection of the list.</summary>
    public event Action? CommitSelectionChanged;

    public IReadOnlyList<CommitFileItem> SelectedCommitFiles => _selectedCommitFiles;

    public IReadOnlyList<ITreeRow> SelectedCommitRows { get; private set; } = [];

    /// <summary>True while the rows of the list change. The selection events of that moment are not from the user.</summary>
    public bool IsChangingCommitRows { get; private set; }

    /// <param name="primary">The row that single-file commands use. A folder gives them no file.</param>
    public void SetSelectedCommitRows(IReadOnlyList<ITreeRow> rows, ITreeRow? primary)
    {
        if (IsCommitFilesStale || IsChangingCommitRows || _commitTree is null)
        {
            return;
        }

        SelectedCommitRows = rows;
        SelectedCommitFile = (primary as CommitFileRow ?? rows.OfType<CommitFileRow>().FirstOrDefault())?.File;
        var files = _commitTree.FilesOf(rows);
        if (files.SequenceEqual(_selectedCommitFiles))
        {
            return;
        }

        _selectedCommitFiles = files;
        App.FireAndForget(LoadCommitFilesDiffAsync(files), "Load file diff");
    }

    public void SelectCommitRows(IReadOnlyList<ITreeRow> rows)
    {
        if (IsCommitFilesStale)
        {
            return;
        }

        SetSelectedCommitRows(rows, rows.FirstOrDefault());
        CommitSelectionChanged?.Invoke();
    }

    public void SetCommitFolderExpanded(FileFolderRow folder, bool expanded, bool withSubfolders = false)
    {
        if (IsCommitFilesStale || _commitTree is not { } tree)
        {
            return;
        }

        var selected = SelectedCommitRows;
        ChangeCommitRows(() => tree.SetExpanded(folder, expanded, withSubfolders));
        SelectCommitRows(tree.VisibleSelection(selected, folder));
    }

    public (bool AllExpanded, bool AllCollapsed) CommitFolderExpansion(FileFolderRow folder) =>
        _commitTree?.Expansion(folder) ?? (true, true);

    public ITreeRow? CommitRowParent(ITreeRow row) => _commitTree?.ParentOf(row);

    partial void OnFilesAsTreeChanged(bool value)
    {
        if (_commitTree is null || IsCommitFilesStale)
        {
            return;
        }

        var files = _selectedCommitFiles;
        ShowCommitTree(CommitFiles);
        SelectCommitRows(_commitTree.RowsFor(files));
    }

    private void ShowCommitFiles(IReadOnlyList<FileChange> changes)
    {
        var fileItems = changes
            .Select(change => new CommitFileItem(
                change.Path,
                change.OldPath,
                $"{StatusLetter(change.Status)}  {change.Path}",
                change.Status))
            .ToList();

        // Closed folders stay closed only while the same commit or pair is shown.
        var key = IsComparingCommits ? $"{_comparisonFromSha}..{_comparisonToSha}" : _selectedSha;
        if (!string.Equals(key, _commitFoldersKey, StringComparison.Ordinal))
        {
            _collapsedCommitFolders.Clear();
            _commitFoldersKey = key;
        }

        CommitFiles = new ObservableCollection<CommitFileItem>(fileItems);
        _selectedCommitFiles = [];
        ShowCommitTree(fileItems);
        IsCommitFilesStale = false;
        CancelStaleDelayWhenReplaced();

        if (_commitTree!.FirstFileRow is { } first)
        {
            SelectCommitRows([first]);
        }
        else
        {
            SelectCommitRows([]);
            ShowDiff(fileItems.Count == 0 ? "No file changes" : "Select a file", null);
        }
    }

    private void ShowCommitTree(IReadOnlyList<CommitFileItem> files)
    {
        var tree = new CommitFileTree(files, FilesAsTree, _collapsedCommitFolders);
        ChangeCommitRows(() =>
        {
            _commitTree = tree;
            SelectedCommitRows = [];
            CommitFileRows = tree.Rows;
        });
    }

    private void ClearCommitFiles()
    {
        ChangeCommitRows(() =>
        {
            CommitFiles = [];
            CommitFileRows = null;
            _commitTree = null;
            SelectedCommitRows = [];
            SelectedCommitFile = null;
        });
    }

    private void ChangeCommitRows(Action change)
    {
        IsChangingCommitRows = true;
        try
        {
            change();
        }
        finally
        {
            IsChangingCommitRows = false;
        }
    }
}
