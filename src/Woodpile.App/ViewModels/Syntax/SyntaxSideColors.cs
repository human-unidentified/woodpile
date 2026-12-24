using System.Runtime.CompilerServices;
using Woodpile.App.Highlighting;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>
/// The syntax of one side of a file, with its colors for each theme that drew it. It keeps no text of the
/// file, only a fingerprint of each line, so a large file costs the cache little more than its spans.
/// </summary>
public sealed class SyntaxSideColors(IReadOnlyList<string> lines, HighlightedFile file)
{
    private readonly ConditionalWeakTable<ISyntaxTheme, SyntaxColor?[]> _palettes = [];
    private readonly ulong[] _fingerprints = lines.Select(line => Fingerprint(line)).ToArray();

    /// <summary>An estimate of the memory that the object holds, for the cache limit.</summary>
    internal long EstimatedBytes =>
        file.EstimatedBytes + (8L * (_fingerprints.Length + (2L * file.Scopes.Count)));

    /// <summary>One color for each scope id of the spans. All are null without a theme.</summary>
    public SyntaxColor?[] Palette(ISyntaxTheme? theme) =>
        theme is null ? new SyntaxColor?[file.Scopes.Count] : _palettes.GetValue(theme, file.ColorsFor);

    /// <summary>
    /// The spans of a line of the file (1-based, as git counts). They are empty when the diff row has
    /// another text than the parsed line, for example after a filter or a later change of the file.
    /// </summary>
    public ReadOnlySpan<SyntaxSpan> SpansFor(int number, string rowText)
    {
        if (number < 1 || number > _fingerprints.Length)
        {
            return [];
        }

        var row = rowText.AsSpan();
        if (row.EndsWith('\r'))
        {
            row = row[..^1];
        }

        return Fingerprint(row) == _fingerprints[number - 1] ? file.Line(number - 1) : [];
    }

    // The length and a hash of the text. The hash changes with each start of the app, so it stays in memory.
    private static ulong Fingerprint(ReadOnlySpan<char> line) =>
        ((ulong)(uint)line.Length << 32) | (uint)string.GetHashCode(line, StringComparison.Ordinal);
}
