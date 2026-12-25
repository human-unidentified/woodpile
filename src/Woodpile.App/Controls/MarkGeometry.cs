using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.TextFormatting;
using Woodpile.Git.Model;

namespace Woodpile.App.Controls;

/// <summary>
/// Where the marked characters of a line are drawn. It reads each glyph once, because a lookup for each
/// mark walks all runs of the line again, and that freezes the UI on long lines.
/// </summary>
internal static class MarkGeometry
{
    /// <param name="line">The first layout line. A line separator starts another one, which the row does not show.</param>
    /// <param name="marks">Ranges of the drawn text, in order and without overlap.</param>
    public static Rect[] Of(TextLine line, IReadOnlyList<TextRange> marks)
    {
        var rects = new List<Rect>(marks.Count);
        var x = line.Start;
        var position = line.FirstTextSourceIndex;
        foreach (var run in line.TextRuns)
        {
            if (run is not ShapedTextRun shaped)
            {
                x += run is DrawableTextRun drawable ? drawable.Size.Width : 0;
                position += run.Length;
                continue;
            }

            // Runs of right to left text are not in text order, so the run tells where it starts.
            var start = MemoryMarshal.TryGetString(shaped.Text, out _, out var index, out _) ? index : position;
            position += run.Length;
            var glyphs = shaped.GlyphRun.GlyphInfos;
            if (glyphs.Count == 0)
            {
                continue;
            }

            var firstCluster = int.MaxValue;
            for (var i = 0; i < glyphs.Count; i++)
            {
                firstCluster = Math.Min(firstCluster, glyphs[i].GlyphCluster);
            }

            // All glyphs of a cluster carry the position of its first character. The cluster ends where
            // the next cluster starts, or where the run ends. In right to left text the clusters go down.
            var clusterBase = start - firstCluster;
            var runEnd = start + run.Length;
            var descending = glyphs[0].GlyphCluster > glyphs[^1].GlyphCluster;
            var hasGroup = false;
            var hasPrevious = false;
            var previousCluster = 0;
            var groupCluster = 0;
            var groupX = 0.0;
            var groupAdvance = 0.0;
            for (var i = 0; i < glyphs.Count; i++)
            {
                var cluster = glyphs[i].GlyphCluster;
                var advance = glyphs[i].GlyphAdvance;
                if (!hasGroup || cluster != groupCluster)
                {
                    if (hasGroup)
                    {
                        var end = descending
                            ? hasPrevious ? clusterBase + previousCluster : runEnd
                            : clusterBase + cluster;
                        AddMark(rects, marks, clusterBase + groupCluster, end, groupX, groupAdvance);
                        previousCluster = groupCluster;
                        hasPrevious = true;
                    }

                    groupCluster = cluster;
                    groupX = x;
                    groupAdvance = 0;
                    hasGroup = true;
                }

                groupAdvance += advance;
                x += advance;
            }

            if (hasGroup)
            {
                var end = descending && hasPrevious ? clusterBase + previousCluster : runEnd;
                AddMark(rects, marks, clusterBase + groupCluster, end, groupX, groupAdvance);
            }
        }

        return rects.ToArray();
    }

    private static void AddMark(List<Rect> rects, IReadOnlyList<TextRange> marks, int start, int end, double x, double advance)
    {
        if (advance <= 0 || !IsMarked(marks, start, end))
        {
            return;
        }

        if (rects.Count > 0 && Math.Abs(rects[^1].Right - x) < 0.5)
        {
            rects[^1] = rects[^1].WithWidth(x + advance - rects[^1].X);
        }
        else
        {
            rects.Add(new Rect(x, 0, advance, 0));
        }
    }

    // A cluster is marked when a mark touches any of its characters. A mark that ends where the
    // cluster starts, or starts where it ends, does not touch it.
    private static bool IsMarked(IReadOnlyList<TextRange> marks, int start, int end)
    {
        if (end <= start)
        {
            return false;
        }

        var low = 0;
        var high = marks.Count - 1;
        var candidate = -1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (marks[middle].Start + marks[middle].Length > start)
            {
                candidate = middle;
                high = middle - 1;
            }
            else
            {
                low = middle + 1;
            }
        }

        return candidate >= 0 && marks[candidate].Start < end;
    }
}
