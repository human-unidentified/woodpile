using System.Runtime.CompilerServices;
using Woodpile.App.Highlighting;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>
/// The syntax of one side of a file, with its colors for each theme that drew it. It keeps no text of the
/// file, only a fingerprint of each line, so a large file costs the cache little more than its spans.
/// </summary>
public sealed class SyntaxSideColors
{
    private readonly ConditionalWeakTable<ISyntaxTheme, SyntaxColor?[]> _palettes = [];
    private readonly ulong[] _fingerprints;
    private readonly HighlightedFile _file;
    private readonly ulong? _firstLineWithoutBomFingerprint;
    private readonly SyntaxSpan[]? _firstLineWithoutBomSpans;

    public SyntaxSideColors(IReadOnlyList<string> lines, HighlightedFile file)
    {
        _file = file;
        _fingerprints = lines.Select(line => Fingerprint(line)).ToArray();
        if (lines.Count == 0 || !lines[0].StartsWith('\uFEFF'))
        {
            return;
        }

        _firstLineWithoutBomFingerprint = Fingerprint(lines[0].AsSpan(1));
        if (file.LineCount == 0)
        {
            return;
        }

        var spans = file.Line(0);
        if (spans.Length > 0)
        {
            var adjusted = new SyntaxSpan[spans.Length];
            for (var i = 0; i < spans.Length; i++)
            {
                var span = spans[i];
                adjusted[i] = span with { Start = (ushort)Math.Max(0, span.Start - 1) };
            }

            _firstLineWithoutBomSpans = adjusted;
        }
    }

    /// <summary>An estimate of the memory that the object holds, for the cache limit.</summary>
    internal long EstimatedBytes =>
        _file.EstimatedBytes +
        (8L * (_fingerprints.Length + (2L * _file.Scopes.Count))) +
        (6L * (_firstLineWithoutBomSpans?.Length ?? 0));

    /// <summary>One color for each scope id of the spans. All are null without a theme.</summary>
    public SyntaxColor?[] Palette(ISyntaxTheme? theme) =>
        theme is null ? new SyntaxColor?[_file.Scopes.Count] : _palettes.GetValue(theme, _file.ColorsFor);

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
        var exact = Fingerprint(row);
        if (exact == _fingerprints[number - 1])
        {
            return _file.Line(number - 1);
        }

        // Contents reads blobs without the byte order mark. A diff row keeps it, as git counts offsets.
        if (number == 1 && _firstLineWithoutBomFingerprint == exact)
        {
            return _firstLineWithoutBomSpans;
        }

        if (!row.EndsWith('\r'))
        {
            return [];
        }

        // A diff row keeps the carriage return of CRLF, and Contents keeps one at the end of a file
        // without a final line feed. The parsed line has it removed.
        var withoutCr = Fingerprint(row[..^1]);
        if (withoutCr == _fingerprints[number - 1])
        {
            return _file.Line(number - 1);
        }

        if (number == 1 && _firstLineWithoutBomFingerprint == withoutCr)
        {
            return _firstLineWithoutBomSpans;
        }

        return [];
    }

    // The length and a hash of the text. The hash changes with each start of the app, so it stays in memory.
    private static ulong Fingerprint(ReadOnlySpan<char> line) =>
        ((ulong)(uint)line.Length << 32) | (uint)string.GetHashCode(line, StringComparison.Ordinal);
}
