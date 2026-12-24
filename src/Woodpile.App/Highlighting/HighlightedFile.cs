using System.Runtime.CompilerServices;

namespace Woodpile.App.Highlighting;

/// <summary>Immutable and without colors, so a theme change needs no new parse.</summary>
public sealed class HighlightedFile
{
    private readonly SyntaxSpan[] _spans;
    private readonly int[] _lineStarts;

    internal HighlightedFile(SyntaxSpan[] spans, int[] lineStarts, IReadOnlyList<IReadOnlyList<string>> scopes)
    {
        _spans = spans;
        _lineStarts = lineStarts;
        Scopes = scopes;
    }

    public static HighlightedFile Plain { get; } = new([], [0], []);

    /// <summary>Lines that were parsed. It is less than the file has when a limit stopped the work.</summary>
    public int LineCount => _lineStarts.Length - 1;

    /// <summary>An estimate of the memory that the file holds, for the cache limit.</summary>
    internal long EstimatedBytes =>
        ((long)_spans.Length * Unsafe.SizeOf<SyntaxSpan>())
        + ((long)_lineStarts.Length * sizeof(int))
        + Scopes.Sum(stack => 40L + (stack.Count * IntPtr.Size));

    /// <summary>The scope stack of each scope id, from the outer scope to the inner scope.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Scopes { get; }

    /// <summary>The spans of a line (0-based), sorted and without overlap. Empty for a line with no color.</summary>
    public ReadOnlySpan<SyntaxSpan> Line(int index) =>
        (uint)index < (uint)LineCount
            ? _spans.AsSpan(_lineStarts[index], _lineStarts[index + 1] - _lineStarts[index])
            : [];

    /// <summary>One color for each scope id. Null means the normal text color.</summary>
    public SyntaxColor?[] ColorsFor(ISyntaxTheme theme) => Scopes.Select(theme.ColorOf).ToArray();
}
