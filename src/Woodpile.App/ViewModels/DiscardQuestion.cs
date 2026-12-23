namespace Woodpile.App.ViewModels;

/// <summary>The texts of the question before a discard in Changes.</summary>
public sealed record DiscardQuestion(
    string Title,
    string Question,
    string Detail,
    string ConfirmText,
    bool Dangerous,
    IReadOnlyList<string>? Items)
{
    /// <returns>Null when the discard has nothing to do.</returns>
    /// <param name="fromFolder">A folder row gave the files. The user did not name them one by one, so Cancel is the default.</param>
    public static DiscardQuestion? For(
        IReadOnlyList<FileChangeItem> items,
        DiscardSelection selection,
        bool fromFolder,
        string trashName)
    {
        var repositories = selection.Repositories.ToHashSet(StringComparer.Ordinal);
        var touched = items.Where(item => !repositories.Contains(item.Path)).ToList();
        var untrackedFileCount = selection.UntrackedFiles.Count;
        var notTouched = repositories.Count == 0
            ? string.Empty
            : $" Not touched: {string.Join(", ", selection.Repositories)} ({(repositories.Count == 1 ? "a git repository" : "git repositories")}).";
        if (selection.Tracked.Count == 0 && untrackedFileCount == 0)
        {
            return null;
        }

        if (selection.IsRepository)
        {
            return new DiscardQuestion(
                "Delete repository",
                $"Delete the git repository '{items[0].Path}'?",
                $"The folder and its history are moved to the {trashName}.",
                $"Move to {trashName}",
                fromFolder,
                Items: null);
        }

        IReadOnlyList<string>? listedItems = null;
        if (selection.Tracked.Count == 0)
        {
            if (untrackedFileCount != 1)
            {
                listedItems = touched.Select(item => item.Path).ToList();
            }

            return new DiscardQuestion(
                untrackedFileCount == 1 ? "Delete file" : "Delete files",
                untrackedFileCount == 1 ? $"Delete '{touched[0].Path}'?" : $"Delete {untrackedFileCount} files?",
                $"Files are moved to the {trashName}.{notTouched}",
                $"Move to {trashName}",
                fromFolder,
                listedItems);
        }

        var discardCount = selection.Tracked.Count;
        var trashNote = untrackedFileCount > 0
            ? (untrackedFileCount == 1
                ? $" 1 untracked file is moved to the {trashName}."
                : $" {untrackedFileCount} untracked files are moved to the {trashName}.")
            : string.Empty;
        var single = touched.Count == 1 && untrackedFileCount == 0;
        var lossNote = single
            ? "Your edits in this file will be lost. This cannot be undone."
            : "Your edits in these files will be lost. This cannot be undone.";
        if (discardCount > 1 || untrackedFileCount > 0)
        {
            listedItems = touched.Select(item => item.IsNewOnDisk ? $"{item.Path} (untracked)" : item.Path).ToList();
        }

        return new DiscardQuestion(
            "Discard changes",
            single
                ? $"Discard changes to '{touched[0].Path}'?"
                : $"Discard changes to {discardCount} changed {(discardCount == 1 ? "file" : "files")}?",
            lossNote + trashNote + notTouched,
            "Discard",
            Dangerous: true,
            listedItems);
    }
}
