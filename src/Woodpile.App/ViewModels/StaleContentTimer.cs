using Woodpile.App.ViewModels.Syntax;

namespace Woodpile.App.ViewModels;

/// <summary>
/// The one time limit of a click. Old content stays until new content replaces it, so a pane does not blink.
/// New content that is ready early can use the rest of the limit to get its colors, also in an empty pane.
/// </summary>
internal sealed class StaleContentTimer(IUiDispatcher ui, Action clear)
{
    private IUiTimer? _timer;
    private TaskCompletionSource? _waiting;
    private CancellationToken _waitingLoad;

    /// <summary>True while the limit of a click runs. A quick step from an empty pane keeps this limit.</summary>
    public bool IsRunning => _timer is { IsEnabled: true };

    // A running limit is not restarted: fast selection changes must not keep old content on screen.
    public void Start()
    {
        _timer ??= ui.CreateTimer(SyntaxService.MaxWait, Elapsed);
        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    public void Stop()
    {
        _timer?.Stop();
        _waiting?.TrySetResult();
        _waiting = null;
    }

    /// <summary>
    /// For a load that has its new content. The task ends at the limit. The old content is then not cleared,
    /// because the load replaces it. With no limit that runs, the task is complete.
    /// </summary>
    public Task LimitFor(CancellationToken load)
    {
        if (_timer is not { IsEnabled: true })
        {
            return Task.CompletedTask;
        }

        _waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _waitingLoad = load;
        return _waiting.Task;
    }

    private void Elapsed()
    {
        _timer!.Stop();

        // A cancelled load brings nothing.
        if (_waiting is null || _waitingLoad.IsCancellationRequested)
        {
            clear();
        }

        _waiting?.TrySetResult();
        _waiting = null;
    }
}
