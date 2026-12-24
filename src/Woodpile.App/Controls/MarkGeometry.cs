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
            var firstCluster = int.MaxValue;
            for (var i = 0; i < glyphs.Count; i++)
            {
                firstCluster = Math.Min(firstCluster, glyphs[i].GlyphCluster);
            }

            for (var i = 0; i < glyphs.Count; i++)
            {
                var advance = glyphs[i].GlyphAdvance;
                if (advance > 0 && IsMarked(marks, start + glyphs[i].GlyphCluster - firstCluster))
                {
                    if (rects.Count > 0 && Math.Abs(rects[^1].Right - x) < 0.5)
                    {
                        rects[^1] = rects[^1].WithWidth(x + advance - rects[^1].X);
                    }
                    else
                    {
                        rects.Add(new Rect(x, 0, advance, 0));
                    }
                }

                x += advance;
            }
        }

        return rects.ToArray();
    }

    private static bool IsMarked(IReadOnlyList<TextRange> marks, int index)
    {
        var low = 0;
        var high = marks.Count - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (index < marks[middle].Start)
            {
                high = middle - 1;
            }
            else if (index >= marks[middle].Start + marks[middle].Length)
            {
                low = middle + 1;
            }
            else
            {
                return true;
            }
        }

        return false;
    }
}
