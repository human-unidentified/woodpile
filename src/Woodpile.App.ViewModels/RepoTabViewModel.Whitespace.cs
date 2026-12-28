using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    private DiffWhitespace _diffWhitespace;

    // Each notice changes together with the lines of its pane.
    [ObservableProperty]
    private string? _changesDiffHiddenNotice;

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

        CommitDetails.ReloadDiff();
        FileHistory.Whitespace = _diffWhitespace;
    }
}
