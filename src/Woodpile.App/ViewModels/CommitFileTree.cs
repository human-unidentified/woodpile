namespace Woodpile.App.ViewModels;

/// <summary>The rows of the file list of one commit or comparison.</summary>
public sealed class CommitFileTree(IReadOnlyList<CommitFileItem> files, bool asTree, ISet<string> collapsed)
    : FileListTree<CommitFileItem>(
        files,
        file => file.Path,
        (file, label, depth) => new CommitFileRow(file, label, depth, asTree),
        asTree,
        collapsed,
        isStaged: null)
{
    public CommitFileRow? FirstFileRow => Rows.Cast<ITreeRow>().OfType<CommitFileRow>().FirstOrDefault();
}
