using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    private DiffWhitespace _diffWhitespace;
    private IReadOnlyList<FileHistoryEntry> _fileHistorySelection = [];

    // Each notice changes together with the lines of its pane.
    [ObservableProperty]
    private string? _changesDiffHiddenNotice;

    [ObservableProperty]
    private string? _diffHiddenNotice;

    [ObservableProperty]
    private string? _fileHistoryDiffHiddenNotice;

    // The files that the notice in Changes speaks about. They have no diff that a status refresh can compare.
    private IReadOnlyList<FileChangeItem> _noticeChanges = [];
    private readonly JoinedCheck _noticeCheck = new();

    public DiffWhitespace DiffWhitespace
    {
        get => _diffWhitespace;
        set
        {
            if (_diffWhitespace == value)
            {
                return;
            }

            _diffWhitespace = value;
            NotifyWorkingDiffChange();
            ReloadShownDiffs();
        }
    }

    private bool HidesPartOfShownDiff =>
        _diffWhitespace != DiffWhitespace.Exact || _workingDiffFile?.IgnoresWhitespace == true;

    private void RefreshHiddenDiff() =>
        _ui.Observe(_noticeCheck.RequestAsync(IsNoticeStillTrueAsync, ReloadNoticedDiffAsync), "Refresh working diff");

    private async Task<bool> IsNoticeStillTrueAsync(CancellationToken token)
    {
        try
        {
            return await HiddenChangesCheck.StillHiddenAsync(
                _noticeChanges,
                _diffWhitespace,
                (paths, staged, whitespace) =>
                {
                    token.ThrowIfCancellationRequested();
                    return Session.ReadWorkingDiffAsync(paths, staged, whitespace, token);
                });
        }
        catch (GitException)
        {
            return false;
        }
    }

    // Loads again only when the options no longer hide all changes of a file, so the notice does not flicker.
    private Task ReloadNoticedDiffAsync()
    {
        // The load reads the new state. Until it shows, no refresh may start it a second time.
        _noticeChanges = [];
        return LoadWorkingDiffSelectionAsync(_selectedChanges);
    }

    // The old lines can stay on screen for a moment. Each load takes the actions away before its first await.
    private void ReloadShownDiffs()
    {
        if (_selectedChanges.Count > 0)
        {
            _ui.Observe(LoadWorkingDiffSelectionAsync(_selectedChanges), "Load working diff");
        }

        if (_selectedCommitFiles.Count > 0)
        {
            _ui.Observe(LoadCommitFilesDiffAsync(_selectedCommitFiles), "Load commit diff");
        }

        if (IsFileHistoryView && _fileHistorySelection.Count > 0)
        {
            _ui.Observe(ShowFileHistorySelectionAsync(_fileHistorySelection), "Load file history diff");
        }
    }
}
