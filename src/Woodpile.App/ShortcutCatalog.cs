namespace Woodpile.App;

internal static class ShortcutCatalog
{
    public const string Tabs = "Tabs";
    public const string Repository = "Repository";
    public const string Changes = "Changes";
    public const string History = "History";
    public const string View = "View";
    public const string Diff = "Diff";
    public const string BrowseFiles = "Browse files window";

    public enum Surface
    {
        Menu,
        MenuAndButton,
        ContextMenu,
        Local,
    }

    public sealed record Entry(string Group, string Keys, string Action, Surface Where);

    public static IReadOnlyList<string> Groups { get; } =
        [Tabs, Repository, Changes, History, View, Diff, BrowseFiles];

    public static IReadOnlyList<Entry> Entries { get; } =
    [
        new(Tabs, "Ctrl+T", "Open repository", Surface.MenuAndButton),
        new(Tabs, "Ctrl+W", "Close tab", Surface.Menu),
        new(Tabs, "Ctrl+Tab", "Next tab", Surface.Menu),
        new(Tabs, "Ctrl+Shift+Tab", "Previous tab", Surface.Menu),

        new(Repository, "Ctrl+Shift+B", "Switch branch or create a branch", Surface.MenuAndButton),
        new(Repository, "Ctrl+Shift+E", "Browse files of the repository in a new window", Surface.Menu),
        new(Repository, "Ctrl+Shift+F", "Fetch", Surface.MenuAndButton),
        new(Repository, "Ctrl+Shift+L", "Pull", Surface.MenuAndButton),
        new(Repository, "Ctrl+Shift+P", "Push", Surface.MenuAndButton),

        new(Changes, "Ctrl+Enter", "Commit changes from the commit message box", Surface.MenuAndButton),
        new(Changes, "Ctrl+Shift+S", "Stage all unstaged changes", Surface.MenuAndButton),
        new(Changes, "Ctrl+Shift+M", "Go to the commit message box", Surface.Menu),
        new(Changes, "Ctrl+D", "Open the selected file in the external diff tool", Surface.ContextMenu),
        new(Changes, "Space", "Stage or unstage selected changes", Surface.Local),
        new(Changes, "Delete", "Delete or discard the selected change", Surface.Local),

        new(History, "Ctrl+F", "Search history", Surface.Menu),
        new(History, "Ctrl+Shift+A", "Blame the selected file", Surface.ContextMenu),
        new(History, "Enter", "Open commit details in Off layout; activate a sidebar item", Surface.Local),
        new(History, "Space", "Select the focused history commit", Surface.Local),
        new(History, "Up / Down", "Move through sidebar lists", Surface.Local),

        new(View, "Ctrl+1 / Ctrl+2 / Ctrl+3", "Layout: Bottom / Right / Off", Surface.Menu),
        new(View, "Ctrl+B", "Toggle sidebar pin and auto-hide", Surface.MenuAndButton),
        new(View, "Ctrl+Shift+G", "Show Changes", Surface.MenuAndButton),
        new(View, "Ctrl+Shift+H", "Show History", Surface.MenuAndButton),
        new(View, "F5", "Refresh repository", Surface.Menu),
        new(View, "Esc", "Clear search, close blame or details, or dismiss overlay", Surface.Local),

        new(Diff, "Ctrl+A", "Select all lines or text", Surface.Local),
        new(Diff, "Ctrl+C", "Copy the selection", Surface.Local),
        new(Diff, "Up / Down", "Move the line selection in Changes; Shift extends it", Surface.Local),
        new(Diff, "Enter", "Stage the selected lines in Changes", Surface.Local),
        new(Diff, "Esc", "Clear the selection", Surface.Local),
        new(Diff, "Ctrl+G", "Blame: go to a line", Surface.Local),
        new(Diff, "Ctrl+F", "Blame: find in the file", Surface.Local),
        new(Diff, "F3 / Shift+F3", "Blame: next / previous match", Surface.Local),
        new(Diff, "[", "Blame: previous revision of the current line", Surface.Local),
        new(Diff, "Alt+Left / Alt+Right", "Blame: back / forward", Surface.Local),

        new(BrowseFiles, "Up / Down", "Move through the file tree", Surface.Local),
        new(BrowseFiles, "Right / Left", "Expand or collapse a folder; go to the first child or the parent", Surface.Local),
        new(BrowseFiles, "Enter", "Expand or collapse the selected folder", Surface.Local),
        new(BrowseFiles, "F5", "Read the files again", Surface.Local),
        new(BrowseFiles, "Ctrl+W", "Close the window", Surface.Local),
    ];
}
