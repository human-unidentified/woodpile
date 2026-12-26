using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    // The first belongs to the lines on screen, the second to the load that runs.
    private ShownChanges _shownChanges = ShownChanges.None;
    private ShownChanges _loadingChanges = ShownChanges.None;

    // The load or the check that runs now.
    private object? _changesRun;
    private bool _checkChangesAgain;
    private bool _rereadShownChanges;

    internal ShownChanges.StampReader ReadStamp { get; set; } = ChangeStamp.Read;

    // The load replaces an older content of the same selection, and only when the content is different.
    private bool _isChangesRefresh;

    private StaleContentTimer StaleChangesDiff =>
        _staleChangesDiff ??= new StaleContentTimer(_ui, () => ShowChangesDiff(_nextChangesDiffHeader, null));

    private Task LoadWorkingDiffSelectionAsync(IReadOnlyList<FileChangeItem> changes, bool isRefresh = false)
    {
        _isChangesRefresh = isRefresh;
        _rereadShownChanges = false;
        if (!_shownChanges.IsFor(changes))
        {
            _shownChanges = ShownChanges.None;
        }

        _loadingChanges = new ShownChanges(RepoPath, changes, _lastStatus, ReadStamp, isRefresh ? _shownChanges : null);
        return RunChangesAsync(() => ReadWorkingDiffSelectionAsync(changes));
    }

    /// <summary>After a status refresh with the same selection. It starts git only for files that changed.</summary>
    private void RefreshShownChanges()
    {
        if (_changesRun is not null)
        {
            _checkChangesAgain = true;
            return;
        }

        _ui.Observe(RunChangesAsync(CheckShownChangesAsync), "Refresh working diff");
    }

    // A newer run takes the place of this one. Many refreshes during a run ask for one more check.
    private async Task RunChangesAsync(Func<Task> action)
    {
        var run = _changesRun = new object();
        _checkChangesAgain = false;
        try
        {
            await action();
        }
        finally
        {
            if (ReferenceEquals(_changesRun, run))
            {
                _changesRun = null;
                if (_checkChangesAgain && !_disposed)
                {
                    RefreshShownChanges();
                }
            }
        }
    }

    private async Task CheckShownChangesAsync()
    {
        CancelAndDispose(ref _changesDiffCancellation);
        var cancellation = _changesDiffCancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var shown = _shownChanges;
        if (_rereadShownChanges)
        {
            _rereadShownChanges = false;
            shown.ForgetStamps();
        }

        try
        {
            if (await shown.ReadChangedAsync(_lastStatus, token) is not { } stamps)
            {
                return;
            }

            token.ThrowIfCancellationRequested();
            if (_workingChange is { } change && _workingDiffFile is { } file
                && await ReadSameWorkingDiffAsync(change, file, token) is { } same)
            {
                token.ThrowIfCancellationRequested();
                shown.Accept(change, stamps[change], same.NewBlobId);
                return;
            }

            token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // A diff with hunks is known to be different here. Its load takes the actions away at once.
        await LoadWorkingDiffSelectionAsync(_selectedChanges, isRefresh: _workingDiffFile is null);
    }

    // The same content keeps its object, so the view keeps the scroll position and the selection.
    private IReadOnlyList<DiffLine>? TakeChangesDiff(string header, IReadOnlyList<DiffLine>? lines)
    {
        if (lines is null)
        {
            return null;
        }

        _shownChanges = _loadingChanges;
        if (!IsRefreshWithoutChange(header, lines))
        {
            return lines;
        }

        // A selection of several files compares each file on its own.
        if (_workingChange is { } change)
        {
            _shownChanges.KeepShown(change);
        }

        return ChangesDiffLines;
    }

    private bool IsRefreshWithoutChange(string header, IReadOnlyList<DiffLine> lines) =>
        _isChangesRefresh
        && string.Equals(ChangesDiffHeader, header, StringComparison.Ordinal)
        && ChangesDiffLines?.SequenceEqual(lines) == true;

    private Task<IReadOnlyList<DiffLine>> ColorChangesDiffAsync(
        string header,
        IReadOnlyList<DiffLine> lines,
        IReadOnlyList<SyntaxFileSource?> sources,
        CancellationToken token)
    {
        if (IsRefreshWithoutChange(header, lines))
        {
            return Task.FromResult(lines);
        }

        // The old content of a refresh has no limit until the new content is here. Now only the colors can wait.
        if (_isChangesRefresh && IsChangesDiffOnScreen)
        {
            StaleChangesDiff.Start();
        }

        return WithColorsAsync(IsChangesDiffOnScreen, ColorDeadline(_staleChangesDiff, token), lines, sources, token);
    }

    /// <summary>
    /// Ask it before the question of a discard. The pane can be older than the disk for a moment, and the user must
    /// know about edits that it did not show. The pane then loads again behind the question.
    /// </summary>
    /// <returns>The line for the question, or null.</returns>
    public async Task<string?> ReadDiscardNoticeAsync(IReadOnlyList<FileChangeItem> items)
    {
        var changed = await _shownChanges.FindChangedFilesAsync(items);
        if (changed.Count == 0)
        {
            return null;
        }

        RefreshShownChanges();
        return DiscardQuestion.ChangedNotice(
            changed.Select(item => item.Path).ToList(),
            _diffWhitespace != DiffWhitespace.Exact,
            changed.All(item => item.OnlySize),
            changed.All(item => item.LineEndingOnly));
    }

    /// <summary>The user asks for it, so the shown files are read again even when they look the same.</summary>
    public Task RefreshByUserAsync()
    {
        _rereadShownChanges = true;
        return RefreshInfoAsync();
    }
}
