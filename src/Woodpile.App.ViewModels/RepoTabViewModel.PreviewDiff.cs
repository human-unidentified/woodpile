using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public sealed partial class RepoTabViewModel
{
    /// <summary>The lines of a diff of several files for its own window. They get syntax colors.</summary>
    public IReadOnlyList<DiffLine> PreviewDiff(IReadOnlyList<DiffFile> files, string emptyText)
    {
        var (lines, sources) = PreviewDiffLines.Build(files, emptyText, nameOneFile: true);
        return _syntax.Attach(SyntaxRepository, lines, sources);
    }
}
