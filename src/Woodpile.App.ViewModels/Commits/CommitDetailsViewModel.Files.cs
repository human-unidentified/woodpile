using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public sealed partial class CommitDetailsViewModel
{
    private readonly HashSet<string> _collapsedCommitFolders = new(StringComparer.Ordinal);
    private string? _commitFoldersKey;
    private CommitFileTree? _commitTree;
    private HashSet<string>? _keptCommitKeys;
    private IReadOnlyList<CommitFileItem> _selectedCommitFiles = [];

    [ObservableProperty]
    private TreeRowsSource<ITreeRow>? _commitFileRows;

    /// <summary>The window must show <see cref="SelectedCommitRows"/> as the selection of the list.</summary>
    public event Action? CommitSelectionChanged;

    /// <summary>
    /// The list has new rows. The window scrolls to the given offset (null keeps the offset) and, when the
    /// second value is true, brings the selected row into view.
    /// </summary>
    public event Action<double?, bool>? CommitRowsShown;

    /// <summary>The window must write <see cref="CommitListOffset"/> before the rows go away.</summary>
    public event Action? CommitRowsClearing;

    public double CommitListOffset { get; set; }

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
        _ui.Observe(LoadCommitFilesDiffAsync(files), "Load file diff");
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

    public void SelectCommitFile(string path)
    {
        if (IsCommitFilesStale || _commitTree is not { } tree || CommitFiles.FirstOrDefault(file => file.Path == path) is not { } file)
        {
            return;
        }

        IReadOnlyList<ITreeRow> rows = [];
        ChangeCommitRows(() => rows = tree.RowsFor([file]));
        SelectCommitRows(rows);
        CommitRowsShown?.Invoke(null, true);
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

    internal void RefreshCommitTreeOnFilesAsTreeChanged()
    {
        if (_commitTree is null || IsCommitFilesStale)
        {
            return;
        }

        var files = _selectedCommitFiles;
        ShowCommitTree(CommitFiles);
        SelectCommitRows(_commitTree.RowsFor(files));
        CommitRowsShown?.Invoke(null, true);
    }

    private void ShowCommitFiles(IReadOnlyList<FileChange> changes)
    {
        var fileItems = changes
            .Select(change => new CommitFileItem(
                change.Path,
                change.OldPath,
                $"{FileStatusName.Letter(change.Status)}  {change.Path}",
                change.Status)
            {
                BlobOid = change.NewOid,
                // A deleted entry has only the old mode.
                Kind = (change.NewMode ?? (change.OldMode == "160000" ? change.OldMode : null)) switch
                {
                    "160000" => TreeEntryKind.Submodule,
                    "120000" => TreeEntryKind.Symlink,
                    _ => TreeEntryKind.Blob,
                },
                Mode = change.NewMode,
            })
            .ToList();

        // Closed folders stay closed only while the same commit or pair is shown.
        var key = IsComparingCommits ? $"{_comparisonFromSha}..{_comparisonToSha}" : _selectedSha;
        var isNewContent = !string.Equals(key, _commitFoldersKey, StringComparison.Ordinal);
        var wasCleared = _commitTree is null;
        var selectedKeys = isNewContent ? [] : wasCleared ? _keptCommitKeys ?? [] : SelectedCommitKeys();
        _keptCommitKeys = null;
        if (isNewContent)
        {
            _collapsedCommitFolders.Clear();
            _commitFoldersKey = key;
        }

        CommitFiles = new ObservableCollection<CommitFileItem>(fileItems);
        _selectedCommitFiles = [];
        ShowCommitTree(fileItems);
        IsCommitFilesStale = false;

        // A reload of the same content keeps the selection of the user.
        var selected = _commitTree!.Rows.Cast<ITreeRow>().Where(row => selectedKeys.Contains(row.Key)).ToList();
        var isReload = selected.Count > 0;
        if (!isReload && _commitTree.FirstFileRow is { } first)
        {
            selected = [first];
        }

        _isAutomaticFileSelection = true;
        try
        {
            SelectCommitRows(selected);
        }
        finally
        {
            _isAutomaticFileSelection = false;
        }

        if (selected.Count == 0)
        {
            _staleDetails?.Stop();
            ShowDiff(fileItems.Count == 0 ? "No file changes" : "Select a file", null);
        }

        // A reload keeps the offset, also when the user scrolled away from the selected row.
        if (isReload)
        {
            CommitRowsShown?.Invoke(wasCleared ? CommitListOffset : null, false);
        }
        else
        {
            CommitRowsShown?.Invoke(0, true);
        }
    }

    private HashSet<string> SelectedCommitKeys() => SelectedCommitRows.Select(row => row.Key).ToHashSet();

    private void ShowCommitTree(IReadOnlyList<CommitFileItem> files)
    {
        var tree = new CommitFileTree(files, _filesAsTree(), _collapsedCommitFolders);
        ChangeCommitRows(() =>
        {
            _commitTree = tree;
            SelectedCommitRows = [];
            CommitFileRows = tree.Rows;
        });
    }

    private void ClearCommitFiles()
    {
        // A history reload clears the commit and then selects it again.
        if (_commitTree is not null && SelectedCommitRows.Count > 0)
        {
            _keptCommitKeys = SelectedCommitKeys();
            CommitListOffset = 0;
            CommitRowsClearing?.Invoke();
        }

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
