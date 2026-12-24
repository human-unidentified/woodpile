using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    /// <summary>The diff pane can still show the diff of an older selection. A key in it must not act then.</summary>
    public bool IsShownDiffOutdated =>
        IsFileHistoryView ? _isFileHistoryDiffStale : IsChangesView ? IsChangesDiffOutdated : _isDiffStale;

    private bool IsCommitDiffOnScreen => !IsChangesView && !IsFileHistoryView && !IsBlameView;

    private bool IsChangesDiffOnScreen => IsChangesView && !IsFileHistoryView && !IsBlameView;

    private bool IsFileHistoryDiffOnScreen => IsFileHistoryView && !IsBlameView;

    // After the end of the limit of this click, nothing waits.
    private static Task ColorDeadline(StaleContentTimer? limit, CancellationToken load) =>
        limit?.LimitFor(load) ?? Task.CompletedTask;

    // The lines come with their colors when these are ready before the deadline. A diff that nobody sees
    // does not wait: it asks for no colors until a view shows it.
    private async Task<IReadOnlyList<DiffLine>> WithColorsAsync(
        bool onScreen,
        Task deadline,
        IReadOnlyList<DiffLine> lines,
        IReadOnlyList<SyntaxFileSource?> files,
        CancellationToken token)
    {
        var colored = _syntax.Attach(SyntaxRepository, lines, files);
        if (onScreen)
        {
            await _syntax.WaitForColorsAsync(colored, deadline, token);
        }

        token.ThrowIfCancellationRequested();
        return colored;
    }
}
