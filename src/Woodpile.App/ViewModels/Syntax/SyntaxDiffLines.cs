using System.Collections;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>Diff lines that can get syntax colors. To all other code they are plain diff lines.</summary>
public sealed class SyntaxDiffLines(IReadOnlyList<DiffLine> lines, DiffSyntax syntax) : IReadOnlyList<DiffLine>
{
    public DiffSyntax Syntax { get; } = syntax;

    public int Count => lines.Count;

    public DiffLine this[int index] => lines[index];

    public IEnumerator<DiffLine> GetEnumerator() => lines.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
