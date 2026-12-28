namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    partial void OnFilesAsTreeChanged(bool value)
    {
        // Before the first status there are no rows to change.
        if (StagedRows is not null)
        {
            var previous = SelectedChanges;
            var primaryPath = SelectedChange?.Path;
            UpdateChangeRows(primaryPath);
            ShowChangeSelection(previous, primaryPath, reloadWorkingDiff: false);
            ChangeRowsChanged?.Invoke();
        }

        CommitDetails.RefreshCommitTreeOnFilesAsTreeChanged();
    }
}
