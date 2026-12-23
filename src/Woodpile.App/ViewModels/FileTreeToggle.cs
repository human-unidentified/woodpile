namespace Woodpile.App.ViewModels;

/// <summary>The text of the button that switches the changed files between folders and a flat list.</summary>
public static class FileTreeToggle
{
    public static string Tooltip(bool asTree) => asTree
        ? "Show changed files as a flat list. Changes is always a flat list."
        : "Show changed files as folders. Changes is always a flat list.";
}
