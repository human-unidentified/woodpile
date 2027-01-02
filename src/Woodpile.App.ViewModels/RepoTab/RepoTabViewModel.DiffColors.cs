using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    /// <summary>The diff pane can still show the diff of an older selection. A key in it must not act then.</summary>
    public bool IsShownDiffOutdated =>
        IsFileHistoryView ? FileHistory.IsDiffOutdated : IsChangesView ? IsChangesDiffOutdated : CommitDetails.IsDiffStale;

    private bool IsCommitDiffOnScreen => !IsChangesView && !IsFileHistoryView && !IsBlameView;

    private bool IsChangesDiffOnScreen => IsChangesView && !IsFileHistoryView && !IsBlameView;

    // After the end of the limit of this click, nothing waits.
    private static Task ColorDeadline(StaleContentTimer? limit, CancellationToken load) =>
        limit?.LimitFor(load) ?? Task.CompletedTask;

    private Task<IReadOnlyList<DiffLine>> WithColorsAsync(
        bool onScreen,
        Task deadline,
        IReadOnlyList<DiffLine> lines,
        IReadOnlyList<SyntaxFileSource?> files,
        CancellationToken token) =>
        _syntax.ColorAsync(SyntaxRepository, onScreen, deadline, lines, files, token);
}
