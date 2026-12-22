using System.Globalization;
using System.Text;
using Woodpile.Git.Model;

namespace Woodpile.Git.Ops;

public static class PatchBuilder
{
    public static string Build(
        DiffFile file,
        int hunkIndex,
        IReadOnlySet<int> selectedLineIndexes,
        bool reverse = false)
    {
        if (hunkIndex < 0 || hunkIndex >= file.Hunks.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(hunkIndex));
        }

        var hunk = file.Hunks[hunkIndex];
        ParseStarts(hunk.Header, out var oldStart, out var newStart);

        var body = new StringBuilder();
        var oldCount = 0;
        var newCount = 0;
        var isPartial = false;
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            var line = hunk.Lines[i];
            var selected = selectedLineIndexes.Contains(i);
            char prefix;
            switch (line.Kind)
            {
                case DiffLineKind.Context:
                    prefix = ' ';
                    oldCount++;
                    newCount++;
                    break;
                case DiffLineKind.Added:
                    if (!selected)
                    {
                        isPartial = true;
                    }

                    if (selected)
                    {
                        prefix = '+';
                        newCount++;
                    }
                    else if (reverse)
                    {
                        prefix = ' ';
                        oldCount++;
                        newCount++;
                    }
                    else
                    {
                        continue;
                    }

                    break;
                case DiffLineKind.Removed:
                    if (!selected)
                    {
                        isPartial = true;
                    }

                    if (selected)
                    {
                        prefix = '-';
                        oldCount++;
                    }
                    else if (!reverse)
                    {
                        prefix = ' ';
                        oldCount++;
                        newCount++;
                    }
                    else
                    {
                        continue;
                    }

                    break;
                default:
                    continue;
            }

            body.Append(prefix).Append(line.Text).Append('\n');
            if (line.NoNewline)
            {
                body.Append("\\ No newline at end of file\n");
            }
        }

        var newPath = file.NewPath.Length > 0 ? file.NewPath : file.OldPath;
        // A rename header would undo the rename itself. Both sides use the new path, so only the lines change.
        var oldPath = file.IsRenamed || file.OldPath.Length == 0 ? newPath : file.OldPath;
        var useRegularHeader = isPartial && ((file.IsNewFile && reverse) || (file.IsDeletedFile && !reverse));
        var emitNewFile = file.IsNewFile && !useRegularHeader;
        var emitDeletedFile = file.IsDeletedFile && !useRegularHeader;
        var patch = new StringBuilder();
        patch.Append("diff --git a/").Append(oldPath).Append(" b/").Append(newPath).Append('\n');
        if (emitNewFile)
        {
            patch.Append("new file mode 100644\n");
        }

        if (emitDeletedFile)
        {
            patch.Append("deleted file mode 100644\n");
        }

        patch.Append(emitNewFile ? "--- /dev/null" : "--- a/" + oldPath).Append('\n');
        patch.Append(emitDeletedFile ? "+++ /dev/null" : "+++ b/" + newPath).Append('\n');
        if (oldStart == 0 && oldCount > 0)
        {
            oldStart = 1;
        }

        if (newStart == 0 && newCount > 0)
        {
            newStart = 1;
        }

        patch.Append("@@ -")
            .Append(oldStart.ToString(CultureInfo.InvariantCulture))
            .Append(',')
            .Append(oldCount.ToString(CultureInfo.InvariantCulture))
            .Append(" +")
            .Append(newStart.ToString(CultureInfo.InvariantCulture))
            .Append(',')
            .Append(newCount.ToString(CultureInfo.InvariantCulture))
            .Append(" @@\n");
        patch.Append(body);
        return patch.ToString();
    }

    public static string BuildHunk(DiffFile file, int hunkIndex, bool reverse = false)
    {
        var hunk = file.Hunks[hunkIndex];
        var selected = new HashSet<int>();
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            if (hunk.Lines[i].Kind is DiffLineKind.Added or DiffLineKind.Removed)
            {
                selected.Add(i);
            }
        }

        return Build(file, hunkIndex, selected, reverse);
    }

    private static void ParseStarts(string header, out int oldStart, out int newStart)
    {
        oldStart = 0;
        newStart = 0;
        var tokens = header.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length >= 3)
        {
            oldStart = ParseRangeStart(tokens[1]);
            newStart = ParseRangeStart(tokens[2]);
        }
    }

    private static int ParseRangeStart(string token)
    {
        var value = token[0] is '-' or '+' ? token[1..] : token;
        var comma = value.IndexOf(',');
        if (comma >= 0)
        {
            value = value[..comma];
        }

        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : 0;
    }
}
