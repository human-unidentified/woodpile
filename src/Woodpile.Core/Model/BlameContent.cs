namespace Woodpile.Core.Model;

/// <summary>The text of a file to annotate. <see cref="Lines"/> is filled only for <see cref="BlameContentKind.Text"/>.</summary>
public sealed record BlameContent(BlameContentKind Kind, IReadOnlyList<string> Lines, int LineCount)
{
    public static BlameContent Empty { get; } = new(BlameContentKind.Empty, [], 0);

    public static BlameContent Binary { get; } = new(BlameContentKind.Binary, [], 0);
}
