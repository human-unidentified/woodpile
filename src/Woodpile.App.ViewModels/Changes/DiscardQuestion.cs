using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>The texts of the question before a discard in Changes.</summary>
public sealed record DiscardQuestion(
    string Title,
    string Question,
    string Detail,
    string ConfirmText,
    IReadOnlyList<string>? Items)
{
    public const string HiddenChangesLine = "Changes that the diff options hide are discarded too.";

    /// <param name="exists">Still on disk, or null to count every listed file. Only the texts use it.</param>
    /// <returns>Null when the discard has nothing to do.</returns>
    public static DiscardQuestion? For(
        IReadOnlyList<FileChangeItem> items,
        DiscardSelection selection,
        string trashName,
        Func<string, bool>? exists = null)
    {
        var repositories = selection.Repositories.ToHashSet(StringComparer.Ordinal);
        var touched = items.Where(item => !repositories.Contains(item.Path)).ToList();
        var untrackedFiles = exists is null
            ? selection.UntrackedFiles
            : selection.UntrackedFiles.Where(exists).ToList();
        var untrackedFileCount = untrackedFiles.Count;
        // The list shows the same files as the count: a listed new file that is gone is not in it.
        // A folder row is not a file of the selection, so its display stays as it was.
        var surviving = exists is null ? null : untrackedFiles.ToHashSet(StringComparer.Ordinal);
        var listed = selection.UntrackedFiles.ToHashSet(StringComparer.Ordinal);
        var shownItems = touched
            .Where(item => surviving is null || !listed.Contains(item.Path) || surviving.Contains(item.Path))
            .ToList();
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
                Items: null);
        }

        IReadOnlyList<string>? listedItems = null;
        if (selection.Tracked.Count == 0)
        {
            if (untrackedFileCount != 1)
            {
                listedItems = shownItems.Select(item => item.Path).ToList();
            }

            return new DiscardQuestion(
                untrackedFileCount == 1 ? "Delete file" : "Delete files",
                untrackedFileCount == 1 ? $"Delete '{untrackedFiles[0]}'?" : $"Delete {untrackedFileCount} files?",
                $"Files are moved to the {trashName}.{notTouched}",
                $"Move to {trashName}",
                listedItems);
        }

        var discardCount = selection.Tracked.Count;
        var trashNote = untrackedFileCount > 0 ? " " + TrashNote(selection, untrackedFiles, trashName) : string.Empty;
        var single = touched.Count == 1 && untrackedFileCount == 0;
        var lossNote = single
            ? "Your edits in this file will be reverted. Woodpile keeps a backup in Actions > Backups."
            : "Your edits in these files will be reverted. Woodpile keeps a backup in Actions > Backups.";
        if (discardCount > 1 || untrackedFileCount > 0)
        {
            listedItems = shownItems.Select(item => item.IsNewOnDisk ? $"{item.Path} (untracked)" : item.Path).ToList();
        }

        return new DiscardQuestion(
            "Discard changes",
            single
                ? $"Discard changes to '{touched[0].Path}'?"
                : $"Discard changes to {discardCount} changed {(discardCount == 1 ? "file" : "files")}?",
            lossNote + trashNote + notTouched,
            "Discard",
            listedItems);
    }

    /// <param name="changed">Files that are different on disk from what the pane showed.</param>
    /// <param name="onlySize">The pane shows no content of the changed files, only a size or a placeholder.</param>
    /// <param name="normalizedText">The pane shows the lines with one kind of line ending, so an ending change is not in them.</param>
    public static string ChangedNotice(
        IReadOnlyList<string> changed,
        bool hidesWhitespace = false,
        bool onlySize = false,
        bool normalizedText = false)
    {
        const int maxNames = 3;
        var more = changed.Count > maxNames ? $" and {changed.Count - maxNames} more" : string.Empty;
        var what = changed.Count == 1
            ? $"{changed[0]} changed after you looked at it."
            : $"{changed.Count} files changed after you looked at them: {string.Join(", ", changed.Take(maxNames))}{more}.";
        if (onlySize)
        {
            return $"{what} The diff does not show the new content.";
        }

        if (normalizedText)
        {
            return $"{what} The diff now shows the new content, but not the line ending changes.";
        }

        return $"{what} The diff now shows the new content{(hidesWhitespace ? ", but not the whitespace changes" : string.Empty)}.";
    }

    public static string AllDetail(int changedCount, int newFileCount, string trashName)
    {
        var lossNote = changedCount switch
        {
            0 => string.Empty,
            1 => "1 changed file. Your edits in it will be reverted. Woodpile keeps a backup in Actions > Backups. ",
            _ => $"{changedCount} changed files. Your edits in them will be reverted. Woodpile keeps a backup in Actions > Backups. ",
        };
        var trashNote = newFileCount switch
        {
            0 => string.Empty,
            1 => $"1 new file is moved to the {trashName}. ",
            _ => $"{newFileCount} new files are moved to the {trashName}. ",
        };
        return lossNote + trashNote + "Untracked files are kept.";
    }

    /// <param name="lostFileCount">The files that lose edits.</param>
    public static string WithHiddenChanges(string detail, DiffWhitespace whitespace, int lostFileCount) =>
        whitespace != DiffWhitespace.Exact && lostFileCount > 0
            ? $"{detail}\n{HiddenChangesLine}"
            : detail;

    // A new folder counts as one folder, not as its files. A folder with a nested repository stays, so only
    // its files move. Only the files that still exist count.
    private static string TrashNote(DiscardSelection selection, IReadOnlyList<string> untrackedFiles, string trashName)
    {
        var folders = selection.UntrackedFolders
            .Where(folder => untrackedFiles.Any(file => file.StartsWith(folder, StringComparison.Ordinal))
                && !selection.Repositories.Any(repository => repository.StartsWith(folder, StringComparison.Ordinal)))
            .ToList();
        var files = untrackedFiles.Count(file => !folders.Any(folder => file.StartsWith(folder, StringComparison.Ordinal)));
        var parts = new List<string>(2);
        if (files > 0)
        {
            parts.Add(files == 1 ? "1 untracked file" : $"{files} untracked files");
        }

        if (folders.Count > 0)
        {
            parts.Add(folders.Count == 1 ? "1 untracked folder" : $"{folders.Count} untracked folders");
        }

        var verb = files + folders.Count == 1 ? "is" : "are";
        return $"{string.Join(" and ", parts)} {verb} moved to the {trashName}.";
    }
}
