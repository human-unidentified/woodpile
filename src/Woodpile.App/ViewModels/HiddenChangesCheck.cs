using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>Tells whether the ignore options still hide all changes of files, with few git calls.</summary>
internal static class HiddenChangesCheck
{
    // Windows limits the length of a command line, and git diff cannot read its paths from stdin.
    internal const int MaxPathsLength = 20_000;

    public static async Task<bool> StillHiddenAsync(
        IReadOnlyList<FileChangeItem> changes,
        DiffWhitespace whitespace,
        Func<IReadOnlyList<string>, bool, DiffWhitespace, Task<IReadOnlyList<DiffFile>>> read)
    {
        foreach (var side in changes.GroupBy(change => change.IsStaged))
        {
            foreach (var batch in Batches(side))
            {
                string[] paths = [.. batch.SelectMany(Paths).Distinct(StringComparer.Ordinal)];
                var visible = await read(paths, side.Key, whitespace);
                if (!batch.All(change => WhitespaceDiff.CanHide(Find(visible, change))))
                {
                    return false;
                }

                var exact = await read(paths, side.Key, DiffWhitespace.Exact);
                if (!batch.All(change => WhitespaceDiff.Hides(Find(visible, change), Find(exact, change))))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static IEnumerable<string> Paths(FileChangeItem change) =>
        change.OldPath is { Length: > 0 } oldPath ? [oldPath, change.Path] : [change.Path];

    internal static IEnumerable<IReadOnlyList<FileChangeItem>> Batches(IEnumerable<FileChangeItem> changes)
    {
        var batch = new List<FileChangeItem>();
        var length = 0;
        foreach (var change in changes)
        {
            // Two quotes and a space go around each path.
            var added = Paths(change).Sum(path => path.Length + 3);
            if (batch.Count > 0 && length + added > MaxPathsLength)
            {
                yield return batch;
                batch = [];
                length = 0;
            }

            batch.Add(change);
            length += added;
        }

        if (batch.Count > 0)
        {
            yield return batch;
        }
    }

    private static DiffFile? Find(IReadOnlyList<DiffFile> files, FileChangeItem change) =>
        files.FirstOrDefault(file =>
            string.Equals(file.NewPath, change.Path, StringComparison.Ordinal)
            || string.Equals(file.OldPath, change.Path, StringComparison.Ordinal));
}
