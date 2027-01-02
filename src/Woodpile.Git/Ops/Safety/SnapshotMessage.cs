using System.Globalization;
using System.Text;
using Woodpile.Git.Model;

namespace Woodpile.Git.Ops;

/// <summary>The message of a snapshot commit. It keeps what the tree alone cannot tell.</summary>
/// <param name="ExtraFiles">Files that a restore writes although they can be equal to HEAD.</param>
internal sealed record SnapshotMessage(
    string Branch,
    SnapshotKind Kind,
    int FileCount,
    IReadOnlyList<string> SkippedFiles,
    IReadOnlyList<string> ExtraFiles)
{
    private const string SubjectStart = "woodpile snapshot of ";
    private const string KindStart = "Kind: ";
    private const string FilesStart = "Files: ";
    private const string SkippedStart = "Skipped: ";
    private const string ExtraStart = "Extra: ";

    public static bool IsSnapshotSubject(string subject) => subject.StartsWith(SubjectStart, StringComparison.Ordinal);

    public string Format()
    {
        var text = new StringBuilder();
        text.Append(SubjectStart).Append(Branch).Append("\n\n");
        text.Append(KindStart).Append(Kind).Append('\n');
        text.Append(FilesStart).Append(FileCount.ToString(CultureInfo.InvariantCulture)).Append('\n');
        foreach (var path in SkippedFiles)
        {
            text.Append(SkippedStart).Append(Escape(path)).Append('\n');
        }

        foreach (var path in ExtraFiles)
        {
            text.Append(ExtraStart).Append(Escape(path)).Append('\n');
        }

        return text.ToString();
    }

    public static SnapshotMessage Parse(string text)
    {
        var lines = text.Split('\n');
        var branch = lines[0].StartsWith(SubjectStart, StringComparison.Ordinal) ? lines[0][SubjectStart.Length..] : lines[0];
        var kind = SnapshotKind.Manual;
        var fileCount = 0;
        var skipped = new List<string>();
        var extra = new List<string>();
        foreach (var line in lines.Skip(1))
        {
            if (line.StartsWith(KindStart, StringComparison.Ordinal))
            {
                kind = line[KindStart.Length..] switch
                {
                    nameof(SnapshotKind.Auto) => SnapshotKind.Auto,
                    nameof(SnapshotKind.Safety) => SnapshotKind.Safety,
                    _ => SnapshotKind.Manual,
                };
            }
            else if (line.StartsWith(FilesStart, StringComparison.Ordinal))
            {
                _ = int.TryParse(line[FilesStart.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out fileCount);
            }
            else if (line.StartsWith(SkippedStart, StringComparison.Ordinal))
            {
                skipped.Add(Unescape(line[SkippedStart.Length..]));
            }
            else if (line.StartsWith(ExtraStart, StringComparison.Ordinal))
            {
                extra.Add(Unescape(line[ExtraStart.Length..]));
            }
        }

        return new SnapshotMessage(branch, kind, fileCount, skipped, extra);
    }

    // A file name on Linux can have a line break.
    private static string Escape(string path) =>
        path.Replace("%", "%25", StringComparison.Ordinal)
            .Replace("\n", "%0A", StringComparison.Ordinal)
            .Replace("\r", "%0D", StringComparison.Ordinal);

    private static string Unescape(string path) =>
        path.Replace("%0D", "\r", StringComparison.Ordinal)
            .Replace("%0A", "\n", StringComparison.Ordinal)
            .Replace("%25", "%", StringComparison.Ordinal);
}
