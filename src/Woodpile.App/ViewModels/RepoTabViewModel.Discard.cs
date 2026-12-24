namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    public const string DiscardStoppedText = "Stopped. Nothing was discarded.";

    private string? _discardError;

    /// <summary>The error of a discard that the progress sheet still shows. A close of the tab hides the sheet.</summary>
    public string? UnreadDiscardError =>
        Progress.HasPendingError && Progress.Error == _discardError ? _discardError : null;

    private async Task<string?> ExecuteDiscardAsync(Func<CancellationToken, Task> discard, CancellationToken cancellationToken)
    {
        var started = false;
        var done = false;
        try
        {
            return await ExecuteIndexOperationAsync(async token =>
            {
                started = true;
                try
                {
                    await Task.Run(() => discard(token), token);
                    done = true;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _discardError = UiErrors.Format(exception);
                    // A discard that failed can have changed files. The tab stays busy during this refresh, so a close
                    // of the window waits for the error.
                    await RefreshStatusAfterCommandAsync();
                    throw;
                }
            }, cancellationToken);
        }
        catch (OperationCanceledException exception) when (!done)
        {
            // A close drops a discard that still waits, and the question of the close says so.
            _discardError = started || !Queued.IsDropped ? DiscardStoppedText : null;
            throw new OperationStoppedException(DiscardStoppedText, exception);
        }
    }
}
