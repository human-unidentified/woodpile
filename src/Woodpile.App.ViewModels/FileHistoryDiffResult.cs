using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

internal sealed record FileHistoryDiffResult(
    IReadOnlyList<DiffLine> Lines,
    IReadOnlyList<SyntaxFileSource?> Sources,
    string? HiddenNotice,
    bool IsTruncated,
    int ShownFiles);
