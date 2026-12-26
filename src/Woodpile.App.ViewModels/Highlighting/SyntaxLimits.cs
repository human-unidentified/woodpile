namespace Woodpile.App.Highlighting;

/// <summary>A file of a repository is untrusted input. These limits bound the time and the memory for it.</summary>
public sealed record SyntaxLimits
{
    public const int DefaultMaxFileBytes = 10 * BytesPerMegabyte;

    private const int BytesPerMegabyte = 1024 * 1024;
    private const int LinesPerMegabyte = 50_000;

    private readonly int _maxLineLength = 2_000;
    private readonly int? _maxLines;
    private readonly TimeSpan? _fileTime;

    /// <summary>A larger file gets no color. The line limit and the file time follow it.</summary>
    public int MaxFileBytes { get; init; } = DefaultMaxFileBytes;

    /// <summary>
    /// A longer line is not parsed: it gets no color, and the next line starts from the state before it.
    /// At most 65,535, see <see cref="SyntaxSpan"/>.
    /// </summary>
    public int MaxLineLength
    {
        get => _maxLineLength;
        init => _maxLineLength = Math.Min(value, ushort.MaxValue);
    }

    /// <summary>A file with more lines gets no color. It is 50,000 for each MB of <see cref="MaxFileBytes"/>.</summary>
    public int MaxLines
    {
        get => _maxLines ?? (int)((long)MaxFileBytes * LinesPerMegabyte / BytesPerMegabyte);
        init => _maxLines = value;
    }

    /// <summary>A line that takes this long ends the colors of the file, from that line on.</summary>
    public TimeSpan LineTime { get; init; } = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// The parse time of all lines of a file. The lines after it get no color. It is 1 s for each MB of
    /// <see cref="MaxFileBytes"/>.
    /// </summary>
    public TimeSpan FileTime
    {
        get => _fileTime ?? TimeSpan.FromSeconds((double)MaxFileBytes / BytesPerMegabyte);
        init => _fileTime = value;
    }

    /// <summary>
    /// A line that nests deeper ends the colors of the file, from that line on. Real code stays under 60.
    /// </summary>
    public int MaxDepth { get; init; } = 100;

    /// <summary>
    /// The size of the different scope stacks of a file: 32 for each stack plus its length. Real files stay
    /// under 400,000. The library keeps the stacks, so the highlighter also drops its grammars after this much.
    /// </summary>
    public int MaxScopeData { get; init; } = 1_000_000;
}
