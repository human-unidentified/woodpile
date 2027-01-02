namespace Woodpile.App.ViewModels;

/// <summary>The words about the files that a merge would leave with a conflict.</summary>
public static class ConflictPreviewText
{
    private const int NamedFiles = 3;

    public static string Merge(IReadOnlyList<string> files)
    {
        var names = string.Join(", ", files.Take(NamedFiles));
        var more = files.Count > NamedFiles ? $" and {files.Count - NamedFiles} more" : string.Empty;
        return $"Merging may conflict in {Count(files)}: {names}{more}";
    }

    public static string Compare(IReadOnlyList<string> files) => $"{Count(files)} would conflict on merge";

    public static string List(IReadOnlyList<string> files) => string.Join('\n', files);

    private static string Count(IReadOnlyList<string> files) => files.Count == 1 ? "1 file" : $"{files.Count} files";
}
