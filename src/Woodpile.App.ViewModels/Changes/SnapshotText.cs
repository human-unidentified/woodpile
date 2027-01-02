using System.Globalization;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public static class SnapshotText
{
    public static string Kind(WorktreeSnapshot snapshot) => snapshot.Kind switch
    {
        SnapshotKind.Auto => "Automatic",
        SnapshotKind.Safety => "Before a restore",
        _ => "Manual",
    };

    public static string Time(WorktreeSnapshot snapshot) =>
        snapshot.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public static string Files(int count) => count == 1 ? "1 file" : $"{count} files";

    public static string Description(WorktreeSnapshot snapshot) =>
        snapshot.SkippedFiles.Count == 0
            ? Files(snapshot.FileCount)
            : $"{Files(snapshot.FileCount)}, {snapshot.SkippedFiles.Count} skipped";

    public static string Skipped(IReadOnlyList<string> files)
    {
        const int shown = 10;
        var names = string.Join("\n", files.Take(shown));
        return files.Count > shown
            ? $"Skipped (too large, locked, in a linked folder or not a valid name on Windows):\n{names}\nand {files.Count - shown} more"
            : $"Skipped (too large, locked, in a linked folder or not a valid name on Windows):\n{names}";
    }
}
