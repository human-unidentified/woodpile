using CommunityToolkit.Mvvm.ComponentModel;

namespace Woodpile.App.ViewModels;

public sealed partial class BranchCompareViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConflicts))]
    [NotifyPropertyChangedFor(nameof(ConflictText))]
    [NotifyPropertyChangedFor(nameof(ConflictList))]
    private IReadOnlyList<string> _conflictFiles = [];

    public bool HasConflicts => ConflictFiles.Count > 0;

    public string ConflictText => ConflictPreviewText.Compare(ConflictFiles);

    public string ConflictList => ConflictPreviewText.List(ConflictFiles);

    // It runs after the comparison is on screen, so a slow or failed trial merge changes nothing there.
    private async Task LoadConflictsAsync(long version, CancellationToken token)
    {
        if (_readConflicts is null)
        {
            return;
        }

        try
        {
            var preview = await _readConflicts(CurrentSha, SelectedSha, token);
            if (preview is null)
            {
                return;
            }

            await _ui.InvokeAsync(() =>
            {
                if (!_disposed && version == _loadVersion && !token.IsCancellationRequested)
                {
                    ConflictFiles = preview.Files;
                }
            });
        }
        catch (Exception exception) when (exception is OperationCanceledException || IsExpectedLoadFailure(exception))
        {
            // The preview is only a hint, and the command log has the failure.
        }
    }
}
