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
