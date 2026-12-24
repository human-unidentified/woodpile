using Woodpile.App.Highlighting;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>The colors of one side of a file, for both themes of the app.</summary>
public sealed class SyntaxSideColors(
    IReadOnlyList<string> lines,
    HighlightedFile file,
    SyntaxColor?[] light,
    SyntaxColor?[] dark)
{
    /// <summary>An estimate of the memory that the object holds, for the cache limit.</summary>
    internal long EstimatedBytes =>
        file.EstimatedBytes + lines.Sum(line => 34L + (2L * line.Length)) + (8L * (light.Length + dark.Length));

    /// <summary>One color for each scope id of the spans.</summary>
    public SyntaxColor?[] Palette(bool isDark) => isDark ? dark : light;

    /// <summary>
    /// The spans of a line of the file (1-based, as git counts). They are empty when the diff row has
    /// another text than the parsed line, for example after a filter or a later change of the file.
    /// </summary>
    public ReadOnlySpan<SyntaxSpan> SpansFor(int number, string rowText)
    {
        if (number < 1 || number > lines.Count)
        {
            return [];
        }

        var row = rowText.AsSpan();
        if (row.EndsWith('\r'))
        {
            row = row[..^1];
        }

        return row.SequenceEqual(lines[number - 1]) ? file.Line(number - 1) : [];
    }
}
