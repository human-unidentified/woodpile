namespace Woodpile.App.ViewModels;

/// <summary>Texts of the quick button that switches local branches between a tree and a flat list.</summary>
public static class BranchTreeToggle
{
    private const string AlwaysFolders = "Remote branches and tags are always shown as folders.";

    public static string Tooltip(bool asTree) => asTree
        ? $"Show local branches as a flat list. {AlwaysFolders}"
        : $"Show local branches as folders. {AlwaysFolders}";
}
