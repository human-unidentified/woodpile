namespace Woodpile.App.ViewModels;

public enum RefTreeRowKind
{
    Folder,
    Leaf,
}

/// <summary>One visible line of the sidebar ref tree. Leaves have no FolderKey. Folders have no FullName.</summary>
/// <param name="ContainsCurrent">True for a collapsed folder that holds a current ref.</param>
public sealed record RefTreeRow(
    RefTreeRowKind Kind,
    string Label,
    string? FullName,
    SidebarFolderKey? FolderKey,
    int Depth,
    bool IsExpanded,
    bool ContainsCurrent);
