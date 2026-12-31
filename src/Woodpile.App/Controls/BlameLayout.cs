using Woodpile.Git.Model;

namespace Woodpile.App.Controls;

public enum BlameArea
{
    None,
    Author,
    Gutter,
    Text,
}

/// <summary>Horizontal layout of the blame view: age strip, author column, line numbers, text.</summary>
public readonly record struct BlameColumns(
    double StripWidth,
    double AuthorWidth,
    double ShaX,
    double NameX,
    double DateX,
    double GutterLeft,
    double GutterRight,
    double TextLeft)
{
    public const int ShaChars = 8;
    public const int NameChars = 14;
    public const int DateChars = 13;

    private const int MinTextChars = 30;
    private const double StripPixels = 4.0;
    private const double Padding = 8.0;

    /// <summary>A narrow view drops the date, then the name, so that the text keeps its space.</summary>
    public static BlameColumns Create(
        double charWidth, double gutterWidth, bool showAuthorColumn = true, double width = double.PositiveInfinity)
    {
        if (!showAuthorColumn)
        {
            return new BlameColumns(0, 0, 0, 0, 0, 0, gutterWidth, gutterWidth + Padding);
        }

        var shaX = StripPixels + Padding;
        var nameX = shaX + ((ShaChars + 1) * charWidth);
        var dateX = nameX + ((NameChars + 1) * charWidth);
        var authorWidth = dateX + (DateChars * charWidth) + Padding;
        var widest = width - gutterWidth - 1 - Padding - (MinTextChars * charWidth);
        if (authorWidth > widest)
        {
            authorWidth = Math.Min(dateX, nameX + (NameChars * charWidth) + Padding);
            if (authorWidth > widest)
            {
                authorWidth = Math.Min(nameX, shaX + (ShaChars * charWidth) + Padding);
            }
        }

        return new BlameColumns(
            StripPixels,
            authorWidth,
            shaX,
            nameX,
            dateX,
            authorWidth + 1,
            authorWidth + 1 + gutterWidth,
            authorWidth + 1 + gutterWidth + Padding);
    }

    public BlameArea AreaAt(double x)
    {
        if (x < 0)
        {
            return BlameArea.None;
        }

        if (x < AuthorWidth)
        {
            return BlameArea.Author;
        }

        return x < GutterRight ? BlameArea.Gutter : BlameArea.Text;
    }
}

public static class BlameLayout
{
    /// <summary>The first and last line (0-based, inclusive) that the viewport touches. Empty range: Last &lt; First.</summary>
    public static (int First, int Last) VisibleRange(double offsetY, double viewportHeight, double rowHeight, int lineCount)
    {
        if (lineCount == 0 || rowHeight <= 0)
        {
            return (0, -1);
        }

        var first = Math.Clamp((int)Math.Floor(offsetY / rowHeight), 0, lineCount - 1);
        var last = Math.Clamp((int)Math.Ceiling((offsetY + viewportHeight) / rowHeight), 0, lineCount - 1);
        return (first, last);
    }

    /// <summary>The line at a canvas y position, or -1 when the point is outside the lines.</summary>
    public static int LineAt(double y, double rowHeight, int lineCount)
    {
        if (y < 0 || rowHeight <= 0)
        {
            return -1;
        }

        var line = (int)Math.Floor(y / rowHeight);
        return line < lineCount ? line : -1;
    }

    /// <summary>The scroll offset that shows <paramref name="line"/> with the least movement.</summary>
    public static double OffsetToReveal(int line, double rowHeight, double offsetY, double viewportHeight)
    {
        var top = line * rowHeight;
        var bottom = top + rowHeight;
        if (top < offsetY)
        {
            return top;
        }

        return bottom > offsetY + viewportHeight ? Math.Max(0, bottom - viewportHeight) : offsetY;
    }

    public static int PageLines(double viewportHeight, double rowHeight) =>
        Math.Max(1, (int)Math.Floor(viewportHeight / Math.Max(1, rowHeight)) - 1);

    /// <summary>The first line of the next group, or <paramref name="line"/> when it is in the last group.</summary>
    public static int NextGroupStart(BlameModel model, int line)
    {
        var index = model.GroupIndexOfLine(line);
        return index >= 0 && index + 1 < model.Groups.Count ? model.Groups[index + 1].StartLine : line;
    }

    /// <summary>The first line of the previous group, or <paramref name="line"/> when it is in the first group.</summary>
    public static int PreviousGroupStart(BlameModel model, int line)
    {
        var index = model.GroupIndexOfLine(line);
        return index > 0 ? model.Groups[index - 1].StartLine : line;
    }
}
