namespace Woodpile.App.ViewModels;

public enum FileTreeEntryKind
{
    Folder,
    File,
}

/// <summary>One visible line of a file tree. A folder keeps all files below it, also in collapsed subfolders.</summary>
public sealed record FileTreeEntry<T>(
    FileTreeEntryKind Kind,
    string Label,
    int Depth,
    T? Item,
    string? FolderKey,
    int FileCount,
    bool IsExpanded,
    IReadOnlyList<T> Files);
