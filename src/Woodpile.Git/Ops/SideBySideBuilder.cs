using Woodpile.Git.Model;

namespace Woodpile.Git.Ops;

public static class SideBySideBuilder
{
    public static IReadOnlyList<SideBySideRow> Build(IReadOnlyList<DiffLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var rows = new List<SideBySideRow>(lines.Count);
        var i = 0;
        while (i < lines.Count)
        {
            var line = lines[i];
            if (line.Kind is DiffLineKind.HunkHeader or DiffLineKind.FileHeader)
            {
                rows.Add(new SideBySideRow(line, null));
                i++;
                continue;
            }

            if (line.Kind == DiffLineKind.Context)
            {
                var old = line.OldText is null ? line : line with { Text = line.OldText, OldText = null };
                rows.Add(new SideBySideRow(old, line));
                i++;
                continue;
            }

            if (line.Kind == DiffLineKind.Message)
            {
                rows.Add(new SideBySideRow(line, null));
                i++;
                continue;
            }

            var removed = new List<DiffLine>();
            var added = new List<DiffLine>();
            while (i < lines.Count && lines[i].Kind is DiffLineKind.Removed or DiffLineKind.Added)
            {
                if (lines[i].Kind == DiffLineKind.Removed)
                {
                    removed.Add(lines[i]);
                }
                else
                {
                    added.Add(lines[i]);
                }

                i++;
            }

            var count = Math.Max(removed.Count, added.Count);
            for (var index = 0; index < count; index++)
            {
                rows.Add(new SideBySideRow(
                    index < removed.Count ? removed[index] : null,
                    index < added.Count ? added[index] : null));
            }
        }

        return rows;
    }
}
