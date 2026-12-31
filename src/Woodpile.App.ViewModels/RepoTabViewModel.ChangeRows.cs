using CommunityToolkit.Mvvm.ComponentModel;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    private readonly ChangeTrees _changeTrees = new();

    [ObservableProperty]
    private TreeRowsSource<ITreeRow>? _stagedRows;

    [ObservableProperty]
    private TreeRowsSource<ITreeRow>? _unstagedRows;

    /// <summary>The rows of Changes are about to change. The window saves the scroll offsets and the focus.</summary>
    public event Action? ChangeRowsChanging;

    /// <summary>The rows or the selection of Changes changed. The window shows them.</summary>
    public event Action? ChangeRowsChanged;

    public IReadOnlyList<ITreeRow> SelectedChangeRows => _changeTrees.SelectedRows;

    public bool IsStagedSelected => _changeTrees.IsStagedSelected;

    public FileChangeItem? ToolChange => _changeTrees.ToolFile(SelectedChange);

    /// <summary>True while the rows of a list change. The selection events of that moment are not from the user.</summary>
    public bool IsChangingChangeRows { get; private set; }

    /// <param name="added">The row that the user added to the selection. Single-file commands use its file.</param>
    public void SelectChangeRows(bool isStaged, IReadOnlyList<ITreeRow> rows, ITreeRow? added)
    {
        if (IsChangingChangeRows)
        {
            return;
        }

        _changeTrees.Select(isStaged, rows);
        var files = _changeTrees.SelectedFiles;
        var primary = added switch
        {
            ChangeFileRow row => row.File,
            FileFolderRow folder => _changeTrees.Tree(isStaged).FilesOf([folder]).FirstOrDefault(),
            _ => SelectedChange,
        };
        SetSelectedChanges(files, primary is not null && files.Contains(primary) ? primary : files.LastOrDefault());
        NotifyChangeBlame();
    }

    private void SelectChangeFile(string path)
    {
        foreach (var isStaged in new[] { IsStagedSelected, !IsStagedSelected })
        {
            var tree = _changeTrees.Tree(isStaged);
            if (tree.Files.FirstOrDefault(change => change.Path == path) is not { } file)
            {
                continue;
            }

            IReadOnlyList<ITreeRow> rows = [];
            ChangeRows(() => rows = tree.RowsFor([file]));
            SelectChangeRows(isStaged, rows, rows[0]);
            ChangeRowsChanged?.Invoke();
            return;
        }
    }

    private void NotifyChangeBlame()
    {
        OnPropertyChanged(nameof(CanBlameSelectedChange));
        OnPropertyChanged(nameof(ChangeBlameToolTip));
    }

    /// <summary>The files of the rows. A folder gives all its files in its list.</summary>
    public IReadOnlyList<FileChangeItem> ChangeFilesOf(bool isStaged, IEnumerable<ITreeRow> rows) =>
        _changeTrees.Tree(isStaged).FilesOf(rows);

    public void SetChangeFolderExpanded(FileFolderRow folder, bool expanded, bool withSubfolders = false)
    {
        ChangeRows(() => _changeTrees.SetExpanded(folder, expanded, withSubfolders));
        SelectChangeRows(IsStagedSelected, SelectedChangeRows, added: null);
        ChangeRowsChanged?.Invoke();
    }

    public (bool AllExpanded, bool AllCollapsed) ChangeFolderExpansion(FileFolderRow folder) =>
        _changeTrees.Tree(folder.IsStaged == true).Expansion(folder);

    private void UpdateChangeRows(string? primaryPath)
    {
        var staged = StagedChanges;
        var unstaged = UnstagedChanges;
        if (_changeTrees.AsTree == FilesAsTree
            && staged.SequenceEqual(_changeTrees.Staged.Files)
            && unstaged.SequenceEqual(_changeTrees.Unstaged.Files)
            && StagedRows is not null)
        {
            return;
        }

        ChangeRowsChanging?.Invoke();
        ChangeRows(() =>
        {
            _changeTrees.Update(staged, unstaged, FilesAsTree, primaryPath);
            StagedRows = _changeTrees.Staged.Rows;
            UnstagedRows = _changeTrees.Unstaged.Rows;
        });
    }

    /// <summary>Gives the selected files of the rows to the actions and to the diff.</summary>
    private void ShowChangeSelection(IReadOnlyList<FileChangeItem> previous, string? primaryPath, bool reloadWorkingDiff)
    {
        var files = _changeTrees.SelectedFiles;
        if (files.Count == 0)
        {
            SetSelectedChanges([], null);
            return;
        }

        var primary = files.FirstOrDefault(file => string.Equals(file.Path, primaryPath, StringComparison.Ordinal))
            ?? files[^1];
        if (!files.SequenceEqual(previous) || !Equals(primary, SelectedChange))
        {
            SetSelectedChanges(files, primary);
        }
        else if (files.Count == 1)
        {
            _workingChange = primary;
            if (reloadWorkingDiff)
            {
                _ui.Observe(LoadWorkingDiffAsync(primary), "Load working diff");
            }
            else
            {
                RefreshShownChanges();
            }
        }
        else
        {
            RefreshShownChanges();
        }
    }

    private void UpdateSelectionSummary()
    {
        SelectedChangeCount = _selectedChanges.Count;
        SelectedChangesAllUntracked = _selectedChanges.Count > 0 && _selectedChanges.All(item => item.IsNewOnDisk);
        OnPropertyChanged(nameof(SelectedDiscardBlockedReason));
        OnPropertyChanged(nameof(CanDiscardSelectedChange));
        NotifyChangeBlame();
    }

    private void ChangeRows(Action change)
    {
        IsChangingChangeRows = true;
        try
        {
            change();
        }
        finally
        {
            IsChangingChangeRows = false;
        }
    }
}
