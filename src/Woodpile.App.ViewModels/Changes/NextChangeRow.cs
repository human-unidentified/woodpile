namespace Woodpile.App.ViewModels;

/// <summary>Finds the file that gets the focus when files leave their list of Changes.</summary>
public static class NextChangeRow
{
    /// <returns>The key of the first file below the last leaving file, else of the nearest file above. Null when no file row stays.</returns>
    public static string? KeyAfter(TreeRowsSource<ITreeRow> rows, IEnumerable<FileChangeItem> leaving)
    {
        var paths = leaving.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        var files = Enumerable.Range(0, rows.Count).Select(rows.RowAt).OfType<ChangeFileRow>().ToList();
        var last = files.FindLastIndex(row => paths.Contains(row.File.Path));
        if (last < 0)
        {
            return null;
        }

        var next = files.Skip(last + 1).FirstOrDefault()
            ?? files.Take(last).LastOrDefault(row => !paths.Contains(row.File.Path));
        return next?.Key;
    }

    public static bool HasAny(IEnumerable<FileChangeItem> list, IEnumerable<FileChangeItem> files)
    {
        var paths = files.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        return list.Any(file => paths.Contains(file.Path));
    }
}
