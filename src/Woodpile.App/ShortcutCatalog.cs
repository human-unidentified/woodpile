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
    public const string CommandLog = "Command log";
    public const string BrowseFiles = "Browse files window";

    public enum Surface
    {
        Menu,
        MenuAndButton,
        ContextMenu,
        Local,
    }

    public sealed record Entry(
        string Group,
        string Keys,
        string Action,
        Surface Where,
        string? Menu = null,
        ShortcutCommand? Command = null,
        // A second chord of the same command. The menu shows only Keys.
        string? Alias = null);

    public static IReadOnlyList<string> Groups { get; } =
        [Tabs, Repository, Changes, History, View, Diff, Blame, CommandLog, BrowseFiles];

    public static IReadOnlyList<Entry> Entries { get; } =
    [
        new(Tabs, "Ctrl+T", "Open repository", Surface.MenuAndButton, "_Open repository…", ShortcutCommand.OpenRepository, Alias: "Ctrl+O"),
        new(Tabs, "Ctrl+Shift+O", "Recent repositories", Surface.Menu, "_Recent repositories…", ShortcutCommand.RecentRepositories),
        new(Tabs, "Ctrl+W", "Close tab after confirmation", Surface.Menu, "_Close tab", ShortcutCommand.CloseTab),
        new(Tabs, "Ctrl+Tab", "Next tab", Surface.Menu, "_Next tab"),
        new(Tabs, "Ctrl+Shift+Tab", "Previous tab", Surface.Menu, "_Previous tab"),

        new(Repository, "Ctrl+Shift+B", "Switch branch or create a branch", Surface.MenuAndButton, "S_witch branch…", ShortcutCommand.SwitchBranch),
        new(Repository, "Ctrl+Shift+E", "Browse files of the repository in a new window", Surface.MenuAndButton, "_Browse files", ShortcutCommand.BrowseFiles),
        new(Repository, "Ctrl+Shift+F", "Fetch", Surface.MenuAndButton, "_Fetch…", ShortcutCommand.Fetch),
        new(Repository, "Ctrl+Shift+L", "Pull", Surface.MenuAndButton, "_Pull…", ShortcutCommand.Pull),
        new(Repository, "Ctrl+Shift+P", "Push", Surface.MenuAndButton, "P_ush…", ShortcutCommand.Push),
        new(Repository, "Ctrl+Shift+U", "Update all branches", Surface.Menu, "Update _all branches", ShortcutCommand.UpdateAll),

        new(Changes, "Ctrl+Enter", "Commit changes from the commit message box", Surface.MenuAndButton, "_Commit…"),
        new(Changes, "Ctrl+Shift+S", "Stage all unstaged changes", Surface.MenuAndButton, "Stage _all", ShortcutCommand.StageAll),
        new(Changes, "Ctrl+Shift+M", "Go to the commit message box", Surface.Menu, "Go to commit messa_ge", ShortcutCommand.GoToCommitMessage),
        new(Changes, "Ctrl+D", "Open the selected file in the external diff tool, also in a commit window", Surface.ContextMenu, null, ShortcutCommand.ExternalDiff),
        new(Changes, "Space", "Stage or unstage selected changes", Surface.Local),
        new(Changes, "Delete", "Delete or discard the selected change", Surface.Local),

        new(History, "Ctrl+F", "Find in the focused diff, blame file or history", Surface.Menu, "_Find…", ShortcutCommand.Find),
        new(History, "Ctrl+Shift+A", "Blame the selected file", Surface.ContextMenu, null, ShortcutCommand.Blame),
        new(History, "Enter", "Open the commit in a new window; activate a sidebar item", Surface.Local),
        new(History, "Space", "Select the focused history commit", Surface.Local),
        new(History, "Up / Down", "Move through sidebar lists", Surface.Local),
        new(History, "Left / Right / Enter", "Close or open a folder in the sidebar, Changes or commit files", Surface.Local),
        new(History, "F2", "Rename the selected local branch in the sidebar", Surface.Local),
        new(History, "Delete", "Delete the selected branch or tag in the sidebar", Surface.Local),
        new(History, "Menu / Shift+F10", "Open the context menu in the sidebar, history or commit window files", Surface.Local),

        new(View, "Ctrl+1", "Layout: Bottom", Surface.Menu, "_Bottom", ShortcutCommand.LayoutBottom),
        new(View, "Ctrl+2", "Layout: Right", Surface.Menu, "_Right", ShortcutCommand.LayoutRight),
        new(View, "Ctrl+3", "Layout: Off", Surface.Menu, "_Off", ShortcutCommand.LayoutOff),
        new(View, "Ctrl+B", "Toggle sidebar pin and auto-hide", Surface.MenuAndButton, "_Auto-hide", ShortcutCommand.ToggleSidebar),
        new(View, "Ctrl+Shift+G", "Show Changes", Surface.MenuAndButton, "_Changes", ShortcutCommand.ShowChanges),
        new(View, "Ctrl+Shift+H", "Show History", Surface.MenuAndButton, "_History", ShortcutCommand.ShowHistory),
        new(View, "F5", "Refresh the current repository", Surface.Menu, "_Refresh", ShortcutCommand.Refresh),
        new(View, "Esc", "Clear selection or search, close blame or details, dismiss overlay, or ask to stop a running git command (in a text field, Esc clears the selection instead of stopping the command)", Surface.Local),

        new(Diff, "F7 / Shift+F7", "Go to the next / previous change", Surface.Local),
        new(Diff, "Ctrl+F", "Find in the focused diff", Surface.Local),
        new(Diff, "Enter / Shift+Enter / F3 / Shift+F3", "Next / previous diff search match", Surface.Local),
        new(Diff, "Ctrl+A", "Select all lines or text", Surface.Local),
        new(Diff, "Ctrl+C", "Copy the selection", Surface.Local),
        new(Diff, "Up / Down", "Move the line selection in Changes; Shift extends it", Surface.Local),
        new(Diff, "Enter", "Stage the selected lines in Changes", Surface.Local),
        new(Diff, "Esc", "Close diff search or clear the selection", Surface.Local),
        new(Blame, "Ctrl+G", "Go to a line", Surface.Local),
        new(Blame, "Ctrl+F", "Find in the file", Surface.Local),
        new(Blame, "F3 / Shift+F3", "Next / previous match", Surface.Local),
        new(Blame, "Enter / Shift+Enter", "Next / previous match in the search box", Surface.Local),
        new(Blame, "Ctrl+C", "Copy the selection or the current line", Surface.Local),
        new(Blame, "Up / Down / PgUp / PgDn / Home / End", "Move through the file", Surface.Local),
        new(Blame, "Left / Right", "Move the caret; Ctrl moves by word", Surface.Local),
        new(Blame, "Ctrl+Home / Ctrl+End", "Go to the start / end of the file", Surface.Local),
        new(Blame, "Shift with a movement key", "Select text; Home and End select to the start or end of the line", Surface.Local),
        new(Blame, "Ctrl+A", "Select all text", Surface.Local),
        new(Blame, "Menu / Shift+F10", "Open the context menu", Surface.Local),
        new(Blame, "Esc", "Clear the selection, close the search, then close Blame", Surface.Local),
        new(Blame, "Alt+Up / Alt+Down", "Go to the previous / next commit group", Surface.Local),
        new(Blame, "Enter", "Open the current line's commit", Surface.Local),
        new(Blame, "[", "Previous revision of the current line", Surface.Local),
        new(Blame, "Alt+Left / Alt+Right", "Back / forward", Surface.Local),

        new(CommandLog, "Ctrl+C", "Copy the selected commands", Surface.Local),
        new(CommandLog, "Ctrl+Shift+C", "Copy the selected command log rows", Surface.Local),

        new(BrowseFiles, "Ctrl+1 / Ctrl+2 / Ctrl+3", "Show Contents, History or Blame; in the main window, change the details layout", Surface.Local),
        new(BrowseFiles, "Ctrl+P", "Focus the file filter", Surface.Local),
        new(BrowseFiles, "Ctrl+F", "Find in Contents, Blame or the focused diff", Surface.Local),
        new(BrowseFiles, "F3 / Shift+F3", "Next / previous match in Contents, Blame or the focused diff", Surface.Local),
        new(BrowseFiles, "Enter / Shift+Enter", "Next / previous match in a Contents, Blame or diff search box", Surface.Local),
        new(BrowseFiles, "Ctrl+C", "Copy the selection or the current line in Contents or Blame", Surface.Local),
        new(BrowseFiles, "Left / Right / Home / End", "Move the caret in Contents; Ctrl moves by word or to the start or end of the file", Surface.Local),
        new(BrowseFiles, "Shift with a movement key", "Select text in Contents", Surface.Local),
        new(BrowseFiles, "Ctrl+A", "Select all text in Contents", Surface.Local),
        new(BrowseFiles, "Up / Down / PgUp / PgDn / Home / End", "Move through the file tree, the filter results or the history list", Surface.Local),
        new(BrowseFiles, "Right / Left", "Expand or collapse a folder; go to the first child or the parent", Surface.Local),
        new(BrowseFiles, "Enter", "Expand or collapse a folder, or go to the file in the filter results", Surface.Local),
        new(BrowseFiles, "Menu / Shift+F10", "Open the context menu of the file tree, Contents or Blame", Surface.Local),
        new(BrowseFiles, "Esc", "Clear the file filter or the text selection, close search or return from Blame to Contents", Surface.Local),
        new(BrowseFiles, "F5", "Refresh files and history in this Browse window", Surface.Local),
        new(BrowseFiles, "Ctrl+W", "Close the window after confirmation", Surface.Local),
    ];

    public static ShortcutCommand? Find(string chord)
    {
        var normalized = Normalize(chord);
        foreach (var entry in Entries)
        {
            if (entry.Command is { } command
                && (Normalize(entry.Keys) == normalized || (entry.Alias is { } alias && Normalize(alias) == normalized)))
            {
                return command;
            }
        }

        return null;
    }

    public static string Normalize(string chord)
    {
        var parts = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return string.Empty;
        }

        var modifiers = parts[..^1];
        var normalized = new List<string>(4);
        if (HasModifier(modifiers, "Ctrl", "Control", "Cmd"))
        {
            normalized.Add("Ctrl");
        }

        if (HasModifier(modifiers, "Shift"))
        {
            normalized.Add("Shift");
        }

        if (HasModifier(modifiers, "Alt"))
        {
            normalized.Add("Alt");
        }

        normalized.Add(NormalizeKey(parts[^1]));
        return string.Join('+', normalized);
    }

    private static bool HasModifier(string[] modifiers, params string[] names) =>
        modifiers.Any(modifier => names.Contains(modifier, StringComparer.OrdinalIgnoreCase));

    private static string NormalizeKey(string key)
    {
        if (key.Length == 2 && key[0] == 'D' && char.IsAsciiDigit(key[1]))
        {
            return key[1].ToString();
        }

        if (key.StartsWith("NumPad", StringComparison.Ordinal) && key.Length == 7 && char.IsAsciiDigit(key[6]))
        {
            return key[6].ToString();
        }

        return key;
    }
}
