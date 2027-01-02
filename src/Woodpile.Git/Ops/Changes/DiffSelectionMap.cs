using Woodpile.Git.Model;

namespace Woodpile.Git.Ops;

public static class DiffSelectionMap
{
    public static (IReadOnlyList<DiffLine> Lines, IReadOnlyList<(int HunkIndex, int LineIndex)> Map) Flatten(DiffFile file)
    {
        var lines = new List<DiffLine>();
        var map = new List<(int HunkIndex, int LineIndex)>();
        for (var hunkIndex = 0; hunkIndex < file.Hunks.Count; hunkIndex++)
        {
            var hunk = file.Hunks[hunkIndex];
            for (var lineIndex = 0; lineIndex < hunk.Lines.Count; lineIndex++)
            {
                lines.Add(hunk.Lines[lineIndex]);
                map.Add((hunkIndex, lineIndex));
            }
        }

        return (lines, map);
    }

    public static IReadOnlyList<(int HunkIndex, IReadOnlySet<int> LineIndexes)> ToHunkGroups(
        IReadOnlyList<(int HunkIndex, int LineIndex)> map,
        IReadOnlyList<int> selectedFlatIndexes,
        DiffFile file)
    {
        var groups = new Dictionary<int, HashSet<int>>();
        foreach (var flatIndex in selectedFlatIndexes)
        {
            if (flatIndex < 0 || flatIndex >= map.Count)
            {
                continue;
            }

            var (hunkIndex, lineIndex) = map[flatIndex];
            if (hunkIndex < 0 || hunkIndex >= file.Hunks.Count)
            {
                continue;
            }

            var hunk = file.Hunks[hunkIndex];
            if (lineIndex < 0 || lineIndex >= hunk.Lines.Count)
            {
                continue;
            }

            if (hunk.Lines[lineIndex].Kind is not (DiffLineKind.Added or DiffLineKind.Removed))
            {
                continue;
            }

            if (!groups.TryGetValue(hunkIndex, out var lineIndexes))
            {
                lineIndexes = [];
                groups.Add(hunkIndex, lineIndexes);
            }

            lineIndexes.Add(lineIndex);
        }

        return groups
            .OrderByDescending(group => group.Key)
            .Select(group => (group.Key, (IReadOnlySet<int>)group.Value))
            .ToList();
    }
}
