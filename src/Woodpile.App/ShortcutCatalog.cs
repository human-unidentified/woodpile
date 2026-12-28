namespace Woodpile.App;

internal static class ShortcutCatalog
{
    public const string Tabs = "Tabs";
    public const string Repository = "Repository";
    public const string Changes = "Changes";
    public const string History = "History";
    public const string View = "View";
    public const string Diff = "Diff";
    public const string Blame = "Blame";
    public const string BrowseFiles = "Browse files window";

    public enum Surface
    {
        Menu,
        MenuAndButton,
        ContextMenu,
        Local,
    }

    public sealed record Entry(string Group, string Keys, string Action, Surface Where, string? Menu = null);

    public static IReadOnlyList<string> Groups { get; } =
        [Tabs, Repository, Changes, History, View, Diff, Blame, BrowseFiles];

    public static IReadOnlyList<Entry> Entries { get; } =
    [
        new(Tabs, "Ctrl+T", "Open repository", Surface.MenuAndButton, "_Open repository…"),
        new(Tabs, "Ctrl+W", "Close tab", Surface.Menu, "_Close tab"),
        new(Tabs, "Ctrl+Tab", "Next tab", Surface.Menu, "_Next tab"),
        new(Tabs, "Ctrl+Shift+Tab", "Previous tab", Surface.Menu, "_Previous tab"),

        new(Repository, "Ctrl+Shift+B", "Switch branch or create a branch", Surface.MenuAndButton, "S_witch branch…"),
        new(Repository, "Ctrl+Shift+E", "Browse files of the repository in a new window", Surface.MenuAndButton, "_Browse files"),
        new(Repository, "Ctrl+Shift+F", "Fetch", Surface.MenuAndButton, "_Fetch…"),
        new(Repository, "Ctrl+Shift+L", "Pull", Surface.MenuAndButton, "_Pull…"),
        new(Repository, "Ctrl+Shift+P", "Push", Surface.MenuAndButton, "P_ush…"),

        new(Changes, "Ctrl+Enter", "Commit changes from the commit message box", Surface.MenuAndButton, "_Commit…"),
        new(Changes, "Ctrl+Shift+S", "Stage all unstaged changes", Surface.MenuAndButton, "Stage _all"),
        new(Changes, "Ctrl+Shift+M", "Go to the commit message box", Surface.Menu, "Go to commit messa_ge"),
        new(Changes, "Ctrl+D", "Open the selected file in the external diff tool", Surface.ContextMenu),
        new(Changes, "Space", "Stage or unstage selected changes", Surface.Local),
        new(Changes, "Delete", "Delete or discard the selected change", Surface.Local),

        new(History, "Ctrl+F", "Search history", Surface.Menu, "_Find in history"),
        new(History, "Ctrl+Shift+A", "Blame the selected file", Surface.ContextMenu),
        new(History, "Enter", "Open commit details in Off layout; activate a sidebar item", Surface.Local),
        new(History, "Space", "Select the focused history commit", Surface.Local),
        new(History, "Up / Down", "Move through sidebar lists", Surface.Local),
        new(History, "Left / Right / Enter", "Close or open a folder in the sidebar, Changes or commit files", Surface.Local),

        new(View, "Ctrl+1 / Ctrl+2 / Ctrl+3", "Layout: Bottom / Right / Off", Surface.Menu, "_Bottom / _Right / _Off"),
        new(View, "Ctrl+B", "Toggle sidebar pin and auto-hide", Surface.MenuAndButton, "_Auto-hide"),
        new(View, "Ctrl+Shift+G", "Show Changes", Surface.MenuAndButton, "_Changes"),
        new(View, "Ctrl+Shift+H", "Show History", Surface.MenuAndButton, "_History"),
        new(View, "F5", "Refresh repository", Surface.Menu, "_Refresh"),
        new(View, "Esc", "Clear selection or search, close blame or details, dismiss overlay, or ask to stop a running git command (in a text field, Esc clears the selection instead of stopping the command)", Surface.Local),

        new(Diff, "F7 / Shift+F7", "Go to the next / previous change", Surface.Local),
        new(Diff, "Ctrl+F", "Find in the focused diff", Surface.Local),
        new(Diff, "Enter / Shift+Enter", "Next / previous diff search match", Surface.Local),
        new(Diff, "Ctrl+A", "Select all lines or text", Surface.Local),
        new(Diff, "Ctrl+C", "Copy the selection", Surface.Local),
        new(Diff, "Up / Down", "Move the line selection in Changes; Shift extends it", Surface.Local),
        new(Diff, "Enter", "Stage the selected lines in Changes", Surface.Local),
        new(Diff, "Esc", "Close diff search or clear the selection", Surface.Local),
        new(Blame, "Ctrl+G", "Go to a line", Surface.Local),
        new(Blame, "Ctrl+F", "Find in the file", Surface.Local),
        new(Blame, "F3 / Shift+F3", "Next / previous match", Surface.Local),
        new(Blame, "[", "Previous revision of the current line", Surface.Local),
        new(Blame, "Alt+Left / Alt+Right", "Back / forward", Surface.Local),

        new(BrowseFiles, "Ctrl+1 / Ctrl+2 / Ctrl+3", "Show Contents, History or Blame", Surface.Local),
        new(BrowseFiles, "Ctrl+P", "Focus the file filter", Surface.Local),
        new(BrowseFiles, "Up / Down / PgUp / PgDn / Home / End", "Move through the file tree, the filter results or the history list", Surface.Local),
        new(BrowseFiles, "Right / Left", "Expand or collapse a folder; go to the first child or the parent", Surface.Local),
        new(BrowseFiles, "Enter", "Expand or collapse a folder, or go to the file in the filter results", Surface.Local),
        new(BrowseFiles, "Esc", "Clear the file filter and return focus to the tree", Surface.Local),
        new(BrowseFiles, "F5", "Read files and history again", Surface.Local),
        new(BrowseFiles, "Ctrl+W", "Close the window", Surface.Local),
    ];
}
