namespace Woodpile.App.ViewModels;

public static class DiscardTargets
{
    /// <summary>
    /// What a discard of unstaged files touches. Read it before the question, so a file that appears
    /// later is not deleted.
    /// </summary>
    /// <param name="readFolder">The untracked files of an untracked folder.</param>
    public static async Task<(IReadOnlyList<string> Tracked, IReadOnlyList<string> UntrackedFiles, IReadOnlyList<string> UntrackedFolders)> ForSelectionAsync(
        IReadOnlyList<FileChangeItem> items,
        Func<string, Task<IReadOnlyList<string>>> readFolder)
    {
        var tracked = new List<string>();
        var files = new List<string>();
        var folders = new List<string>();
        foreach (var item in items)
        {
            if (item.Status != '?')
            {
                tracked.Add(item.Path);
            }
            else if (item.Path.EndsWith('/') || item.Path.EndsWith('\\'))
            {
                files.AddRange(await readFolder(item.Path));
                folders.Add(item.Path);
            }
            else
            {
                files.Add(item.Path);
            }
        }

        return (tracked, files, folders);
    }

    /// <summary>The paths of all tracked changes. A rename has two.</summary>
    public static IReadOnlyList<string> ForAll(IEnumerable<FileChangeItem> changes) =>
        changes
            .Where(item => item.Status != '?')
            .SelectMany(item => item.Status == 'R' && item.OldPath is { } oldPath ? [item.Path, oldPath] : new[] { item.Path })
            .Distinct(StringComparer.Ordinal)
            .ToList();
}
