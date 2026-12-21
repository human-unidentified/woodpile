namespace Woodpile.Core.Ops;

public sealed record BlameOptions
{
    public static BlameOptions Default { get; } = new();

    /// <summary>Ignore white space changes (<c>-w</c>).</summary>
    public bool IgnoreWhitespace { get; init; }

    /// <summary>Detect lines moved inside the file (<c>-M</c>).</summary>
    public bool DetectMovedLines { get; init; }

    /// <summary>Do not use the revisions from <c>blame.ignoreRevsFile</c> (<c>--ignore-revs-file ""</c>). A missing file still fails.</summary>
    public bool DisableIgnoreRevsFile { get; init; }
}
