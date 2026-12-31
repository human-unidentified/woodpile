using System.Globalization;
using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;

namespace Woodpile.Git.Ops;

public static class PatchBuilder
{
    public static string Build(
        DiffFile file,
        int hunkIndex,
        IReadOnlySet<int> selectedLineIndexes,
        bool reverse = false) =>
        Build(file, [(hunkIndex, selectedLineIndexes)], reverse);

    public static string Build(
        DiffFile file,
        IReadOnlyList<(int HunkIndex, IReadOnlySet<int> LineIndexes)> groups,
        bool reverse = false)
    {
        // The lines of such a diff are not the lines of the file, so the patch would change other text.
        if (file.IgnoresWhitespace)
        {
            throw new InvalidOperationException(PartialChangeOps.HiddenChangesReason);
        }

        if (file.IsTooLarge)
        {
            throw new InvalidOperationException(PartialChangeOps.TooLargeReason);
        }

        if (file.IsTypeChange)
        {
            throw new InvalidOperationException(PartialChangeOps.TypeChangeReason);
        }

        if (groups.Count == 0)
        {
            throw new ArgumentException("Select at least one hunk.", nameof(groups));
        }

        var hunks = new List<HunkPatch>(groups.Count);
        foreach (var group in groups.OrderBy(g => g.HunkIndex))
        {
            if (group.HunkIndex < 0 || group.HunkIndex >= file.Hunks.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(groups));
            }

            if (hunks.Count > 0 && hunks[^1].Index == group.HunkIndex)
            {
                throw new ArgumentException("A hunk is selected twice.", nameof(groups));
            }

            hunks.Add(BuildHunkBody(file.Hunks[group.HunkIndex], group.HunkIndex, group.LineIndexes, reverse));
        }

        var isPartial = hunks.Any(h => h.IsPartial);
        // A link target is one line. A part of its lines joins the old and the new target.
        if (isPartial && file.IsSymbolicLink)
        {
            throw new InvalidOperationException(PartialChangeOps.LinkLinesReason);
        }

        var newPath = file.NewPath.Length > 0 ? file.NewPath : file.OldPath;
        // A rename header would undo the rename itself. Both sides use the new path, so only the lines change.
        var oldPath = file.IsRenamed || file.OldPath.Length == 0 ? newPath : file.OldPath;
        var useRegularHeader = isPartial && ((file.IsNewFile && reverse) || (file.IsDeletedFile && !reverse));
        var emitNewFile = file.IsNewFile && !useRegularHeader;
        var emitDeletedFile = file.IsDeletedFile && !useRegularHeader;
        var patch = new StringBuilder();
        patch.Append("diff --git ").Append(GitQuotedPath.Quote("a/" + oldPath)).Append(' ').Append(GitQuotedPath.Quote("b/" + newPath)).Append('\n');
        if (emitNewFile)
        {
            patch.Append("new file mode ").Append(file.NewMode ?? "100644").Append('\n');
        }

        if (emitDeletedFile)
        {
            patch.Append("deleted file mode ").Append(file.OldMode ?? "100644").Append('\n');
        }

        patch.Append(emitNewFile ? "--- /dev/null" : "--- " + GitQuotedPath.Quote("a/" + oldPath)).Append('\n');
        patch.Append(emitDeletedFile ? "+++ /dev/null" : "+++ " + GitQuotedPath.Quote("b/" + newPath)).Append('\n');

        // git apply uses the start line as a hint in the file as earlier hunks of this patch changed it.
        var shift = 0;
        foreach (var hunk in hunks)
        {
            var oldStart = reverse ? hunk.NewStart + shift : hunk.OldStart;
            var newStart = reverse ? hunk.NewStart : hunk.OldStart + shift;
            shift += reverse ? hunk.OldCount - hunk.NewCount : hunk.NewCount - hunk.OldCount;
            if (oldStart == 0 && hunk.OldCount > 0)
            {
                oldStart = 1;
            }

            if (newStart == 0 && hunk.NewCount > 0)
            {
                newStart = 1;
            }

            patch.Append("@@ -")
                .Append(oldStart.ToString(CultureInfo.InvariantCulture))
                .Append(',')
                .Append(hunk.OldCount.ToString(CultureInfo.InvariantCulture))
                .Append(" +")
                .Append(newStart.ToString(CultureInfo.InvariantCulture))
                .Append(',')
                .Append(hunk.NewCount.ToString(CultureInfo.InvariantCulture))
                .Append(" @@\n");
            patch.Append(hunk.Body);
        }

        // A patch with replacement characters would write them over the original bytes of the file.
        var result = patch.ToString();
        return file.HasDecodingErrors || result.Contains('\uFFFD')
            ? throw new InvalidOperationException("This file is not UTF-8. Stage or discard the whole file.")
            : result;
    }

    public static string BuildHunk(DiffFile file, int hunkIndex, bool reverse = false) =>
        Build(file, [WholeHunk(file, hunkIndex)], reverse);

    public static (int HunkIndex, IReadOnlySet<int> LineIndexes) WholeHunk(DiffFile file, int hunkIndex)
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

        return (hunkIndex, selected);
    }

    private static HunkPatch BuildHunkBody(DiffHunk hunk, int index, IReadOnlySet<int> selectedLineIndexes, bool reverse)
    {
        ParseStarts(hunk.Header, out var oldStart, out var newStart);

        var entries = new List<Entry>();
        var isPartial = false;
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            var line = hunk.Lines[i];
            var selected = selectedLineIndexes.Contains(i);
            switch (line.Kind)
            {
                case DiffLineKind.Context:
                    entries.Add(new Entry(' ', line, Changed: false));
                    break;
                case DiffLineKind.Added:
                    isPartial |= !selected;
                    if (selected)
                    {
                        entries.Add(new Entry('+', line, Changed: false));
                    }
                    else if (reverse)
                    {
                        entries.Add(new Entry(' ', line, Changed: true));
                    }

                    break;
                case DiffLineKind.Removed:
                    isPartial |= !selected;
                    if (selected)
                    {
                        entries.Add(new Entry('-', line, Changed: false));
                    }
                    else if (!reverse)
                    {
                        entries.Add(new Entry(' ', line, Changed: true));
                    }

                    break;
            }
        }

        // The "no newline" marker is true only for the last line of a side. A line that moves to
        // the other side of the patch can lose or gain it, so check each side by its position.
        var lastOld = entries.FindLastIndex(e => e.Prefix != '+');
        var lastNew = entries.FindLastIndex(e => e.Prefix != '-');
        var body = new StringBuilder();
        var oldCount = 0;
        var newCount = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            var (prefix, line, changed) = entries[i];
            var marker = line.NoNewline;
            if (prefix == ' ' && changed)
            {
                var oldMarker = marker && (!reverse || i == lastOld);
                var newMarker = marker && (reverse || i == lastNew);
                if (oldMarker != newMarker)
                {
                    AppendLine(body, '-', line.Text, oldMarker);
                    AppendLine(body, '+', line.Text, newMarker);
                    oldCount++;
                    newCount++;
                    continue;
                }

                marker = oldMarker;
            }
            else if (prefix == '-' && reverse)
            {
                marker = marker && i == lastOld;
            }
            else if (prefix == '+' && !reverse)
            {
                marker = marker && i == lastNew;
            }

            AppendLine(body, prefix, line.Text, marker);
            oldCount += prefix != '+' ? 1 : 0;
            newCount += prefix != '-' ? 1 : 0;
        }

        return new HunkPatch(index, oldStart, newStart, oldCount, newCount, isPartial, body.ToString());
    }

    private static void AppendLine(StringBuilder body, char prefix, string text, bool noNewline)
    {
        body.Append(prefix).Append(text).Append('\n');
        if (noNewline)
        {
            body.Append("\\ No newline at end of file\n");
        }
    }

    private sealed record Entry(char Prefix, DiffLine Line, bool Changed);

    private sealed record HunkPatch(int Index, int OldStart, int NewStart, int OldCount, int NewCount, bool IsPartial, string Body);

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
