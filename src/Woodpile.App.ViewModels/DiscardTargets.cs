using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <param name="UntrackedFiles">The files that go to the Recycle Bin.</param>
/// <param name="IntentToAdd">The files of <paramref name="UntrackedFiles"/> that also have an index entry ("git add -N").</param>
/// <param name="Repositories">Nested repositories that the discard does not touch.</param>
/// <param name="IsRepository">The only selected row is a nested repository, so the discard removes it.</param>
public sealed record DiscardSelection(
    IReadOnlyList<string> Tracked,
    IReadOnlyList<string> UntrackedFiles,
    IReadOnlyList<string> UntrackedFolders,
    IReadOnlyList<string> IntentToAdd,
    IReadOnlyList<string> Repositories,
    bool IsRepository);

public static class DiscardTargets
{
    /// <summary>
    /// What a discard of unstaged files touches. Read it before the question, so a file that appears
    /// later is not deleted.
    /// </summary>
    /// <param name="readFolder">The untracked files of an untracked folder.</param>
    /// <param name="fromFolder">A folder row gave the files.</param>
    public static async Task<DiscardSelection> ForSelectionAsync(
        IReadOnlyList<FileChangeItem> items,
        Func<string, Task<IReadOnlyList<string>>> readFolder,
        bool fromFolder = false)
    {
        var tracked = new List<string>();
        var files = new List<string>();
        var folders = new List<string>();
        var intentToAdd = new List<string>();
        var repositories = new List<string>();
        var isRepository = false;
        foreach (var item in items)
        {
            if (!item.IsNewOnDisk)
            {
                tracked.Add(item.Path);
            }
            else if (item.Status != FileChangeStatus.Untracked)
            {
                files.Add(item.Path);
                intentToAdd.Add(item.Path);
            }
            else if (!IsFolder(item.Path))
            {
                files.Add(item.Path);
            }
            else
            {
                var entries = await readFolder(item.Path);
                // git lists a nested repository as a folder, never its files.
                if (items.Count == 1 && !fromFolder && entries is [var only] && only == item.Path)
                {
                    isRepository = true;
                    files.Add(only);
                }
                else
                {
                    files.AddRange(entries.Where(entry => !IsFolder(entry)));
                    repositories.AddRange(entries.Where(IsFolder));
                }

                folders.Add(item.Path);
            }
        }

        return new DiscardSelection(tracked, files, folders, intentToAdd, repositories, isRepository);
    }

    /// <summary>The paths for an unstage. A rename has two, else the old path stays deleted in the index.</summary>
    public static IReadOnlyList<string> ForUnstage(IEnumerable<FileChangeItem> items) =>
        items
            .SelectMany(item => item.Status == FileChangeStatus.Renamed && item.OldPath is { } oldPath ? [item.Path, oldPath] : new[] { item.Path })
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>The files that the list shows as deleted from disk.</summary>
    public static IReadOnlyList<string> ShownDeleted(IEnumerable<FileChangeItem> items) =>
        items.Where(item => !item.IsStaged && item.Status == FileChangeStatus.Deleted).Select(item => item.Path).ToList();

    public static int CountTouched(IReadOnlyList<FileChangeItem> items, Func<string, bool> hasGitFolder) =>
        // A nested repository stays where it is, so it does not count. git lists it as a folder, so only those rows
        // need a look on disk.
        items.Count(item => !(item.Status == FileChangeStatus.Untracked && IsFolder(item.Path) && hasGitFolder(item.Path)));

    /// <summary>The files whose edits "Discard all" throws away. New files go to the bin with their edits.</summary>
    public static int CountWithLostEdits(IEnumerable<FileChangeItem> items, IReadOnlyList<string> newFiles) =>
        items
            .Where(item => item.Status != FileChangeStatus.Untracked)
            .Select(item => item.Path)
            .Distinct(StringComparer.Ordinal)
            .Except(newFiles, StringComparer.Ordinal)
            .Count();

    private static bool IsFolder(string path) => path.EndsWith('/') || path.EndsWith('\\');

    /// <summary>The paths of all tracked changes. A rename has two.</summary>
    public static IReadOnlyList<string> ForAll(IEnumerable<FileChangeItem> changes) =>
        changes
            .Where(item => item.Status != FileChangeStatus.Untracked)
            .SelectMany(item => item.Status == FileChangeStatus.Renamed && (item.OldPath ?? item.MovedFrom) is { } oldPath ? [item.Path, oldPath] : new[] { item.Path })
            .Distinct(StringComparer.Ordinal)
            .ToList();
}
