namespace Woodpile.App.ViewModels;

internal static class ShortcutLetters
{
    public const char Fetch = 'F';
    public const char Pull = 'L';
    public const char Push = 'P';
    public const char StageAll = 'S';
    public const char CommitMessage = 'M';

    public static readonly IReadOnlyList<char> All = [Fetch, Pull, Push, StageAll, CommitMessage];

    // Letters that other handlers in MainWindow.Shortcuts.cs and BlameView use with the same modifiers.
    public static readonly IReadOnlyList<char> Reserved = ['A', 'B', 'C', 'E', 'G', 'H'];
}
