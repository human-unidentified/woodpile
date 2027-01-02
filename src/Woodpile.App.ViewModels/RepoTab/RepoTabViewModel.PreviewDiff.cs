using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public sealed partial class RepoTabViewModel
{
    /// <summary>The lines of a diff of several files for its own window. They get syntax colors.</summary>
    public (IReadOnlyList<DiffLine> Lines, string? HiddenNotice) PreviewDiff(IReadOnlyList<DiffFile> files, string emptyText, IReadOnlyList<DiffFile>? exactFiles = null)
    {
        var (lines, sources, hiddenNotice) = PreviewDiffLines.Build(files, emptyText, nameOneFile: true, exactFiles);
        return (_syntax.Attach(SyntaxRepository, lines, sources), hiddenNotice);
    }
}
