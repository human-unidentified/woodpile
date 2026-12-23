namespace Woodpile.App.ViewModels;

/// <summary>The rows of one list of Changes.</summary>
public sealed class ChangeFileTree(IReadOnlyList<FileChangeItem> files, bool isStaged, bool asTree, ISet<string> collapsed)
    : FileListTree<FileChangeItem>(
        files,
        file => file.Path,
        (file, label, depth) => new ChangeFileRow(file, label, depth, asTree),
        asTree,
        collapsed,
        isStaged);
