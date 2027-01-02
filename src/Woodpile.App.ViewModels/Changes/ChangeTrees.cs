using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

/// <summary>
/// The two lists of Changes and their selection. Only one list has a selection. An action uses
/// <see cref="SelectedFiles"/>, so it uses exactly the files of the selected rows.
/// </summary>
public sealed class ChangeTrees
{
    private readonly HashSet<string> _collapsedStaged = new(StringComparer.Ordinal);
    private readonly HashSet<string> _collapsedUnstaged = new(StringComparer.Ordinal);

    public ChangeTrees(bool asTree = Settings.UiSettings.DefaultFilesAsTree)
    {
        AsTree = asTree;
        Staged = Build([], isStaged: true);
        Unstaged = Build([], isStaged: false);
    }

    public bool AsTree { get; private set; }

    public ChangeFileTree Staged { get; private set; }

    public ChangeFileTree Unstaged { get; private set; }

    public bool IsStagedSelected { get; private set; }

    public IReadOnlyList<ITreeRow> SelectedRows { get; private set; } = [];

    public IReadOnlyList<FileChangeItem> SelectedFiles => Tree(IsStagedSelected).FilesOf(SelectedRows);

    public ChangeFileTree Tree(bool isStaged) => isStaged ? Staged : Unstaged;

    public void Select(bool isStaged, IReadOnlyList<ITreeRow> rows)
    {
        IsStagedSelected = isStaged;
        SelectedRows = InListOrder(Tree(isStaged), rows.ToHashSet());
    }

    public void ClearSelection() => SelectedRows = [];

    /// <summary>
    /// The file that External diff and Blame use: only a file with a selected row. A selected folder gives no
    /// single file.
    /// </summary>
    public FileChangeItem? ToolFile(FileChangeItem? primary) =>
        primary is not null && SelectedRows.OfType<ChangeFileRow>().Any(row => row.File == primary) ? primary : null;

    /// <summary>
    /// Takes the files of a status. A list with the same files keeps its rows. The selection stays on its
    /// list, by path and folder key. When no selected row is left there and only files were selected,
    /// the file <paramref name="primaryPath"/> is selected in the other list.
    /// </summary>
    /// <returns>Which lists have new rows.</returns>
    public (bool Staged, bool Unstaged) Update(
        IReadOnlyList<FileChangeItem> staged,
        IReadOnlyList<FileChangeItem> unstaged,
        bool asTree,
        string? primaryPath)
    {
        var modeChanged = asTree != AsTree;
        var stagedChanged = modeChanged || !staged.SequenceEqual(Staged.Files);
        var unstagedChanged = modeChanged || !unstaged.SequenceEqual(Unstaged.Files);
        if (!stagedChanged && !unstagedChanged)
        {
            return (false, false);
        }

        var side = IsStagedSelected;
        var onlyFiles = !SelectedRows.OfType<FileFolderRow>().Any();
        var folderKeys = modeChanged ? [] : SelectedRows.OfType<FileFolderRow>().Select(row => row.Key).ToHashSet();
        // A switch between tree and list keeps the files. A folder row has no place in the list.
        var paths = modeChanged
            ? SelectedFiles.Select(file => file.Path).ToHashSet(StringComparer.Ordinal)
            : SelectedRows.OfType<ChangeFileRow>().Select(row => row.File.Path).ToHashSet(StringComparer.Ordinal);
        var hadSelection = SelectedRows.Count > 0;

        AsTree = asTree;
        if (stagedChanged)
        {
            Staged = Build(staged, isStaged: true);
        }

        if (unstagedChanged)
        {
            Unstaged = Build(unstaged, isStaged: false);
        }

        SelectedRows = [];
        if (!hadSelection)
        {
            return (stagedChanged, unstagedChanged);
        }

        var tree = Tree(side);
        var fileRows = tree.RowsFor(tree.Files.Where(file => paths.Contains(file.Path)).ToList());
        var wanted = fileRows.ToHashSet();
        wanted.UnionWith(tree.Rows.Cast<ITreeRow>().Where(row => row is FileFolderRow && folderKeys.Contains(row.Key)));
        SelectedRows = InListOrder(tree, wanted);
        if (SelectedRows.Count == 0 && onlyFiles && primaryPath is not null)
        {
            var other = Tree(!side);
            var moved = other.Files.Where(file => string.Equals(file.Path, primaryPath, StringComparison.Ordinal)).ToList();
            if (moved.Count > 0)
            {
                IsStagedSelected = !side;
                SelectedRows = other.RowsFor(moved);
            }
        }

        return (stagedChanged, unstagedChanged);
    }

    public void SetExpanded(FileFolderRow folder, bool expanded, bool withSubfolders = false)
    {
        var isStaged = folder.IsStaged == true;
        var tree = Tree(isStaged);
        tree.SetExpanded(folder, expanded, withSubfolders);
        if (isStaged == IsStagedSelected && SelectedRows.Count > 0)
        {
            SelectedRows = tree.VisibleSelection(SelectedRows, folder);
        }
    }

    private static List<ITreeRow> InListOrder(ChangeFileTree tree, HashSet<ITreeRow> rows) =>
        rows.Count == 0 ? [] : tree.Rows.Cast<ITreeRow>().Where(rows.Contains).ToList();

    private ChangeFileTree Build(IReadOnlyList<FileChangeItem> files, bool isStaged) =>
        new(files, isStaged, AsTree, isStaged ? _collapsedStaged : _collapsedUnstaged);
}
