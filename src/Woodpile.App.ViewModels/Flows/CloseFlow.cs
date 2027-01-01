using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.ViewModels.Flows;

public sealed class CloseFlow(MainWindowViewModel main, OperationRunner operations, IDialogs dialogs, IUiDispatcher ui)
{
    public enum Result
    {
        Ready,
        Cancelled,
        Ignored,
    }

    private readonly CloseConfirmationFlow _confirmation = new(dialogs);
    private readonly HashSet<RepoTabViewModel> _closingTabs = [];
    private bool _promptOpen;
    private int _generation;

    // Test seam (InternalsVisibleTo): false when the next close request is not ignored because of an earlier one.
    internal bool IsCloseRunning => _promptOpen || _closingTabs.Count > 0;

    public async Task<Result> WindowAsync(bool emergency)
    {
        if (_promptOpen)
        {
            return Result.Ignored;
        }

        if (operations.CloseAfterOperations)
        {
            main.StatusMessage = ProgressStopText.WaitingForClose;
            _promptOpen = true;
            try
            {
                if (await _confirmation.CancelPendingAsync() && operations.CloseAfterOperations)
                {
                    _generation++;
                    KeepWindowOpen();
                    return Result.Cancelled;
                }

                return Result.Ignored;
            }
            finally
            {
                _promptOpen = false;
            }
        }

        var failuresAtStart = operations.QuietFailures;
        List<RepoTabViewModel> busy;
        _promptOpen = true;
        try
        {
            if (main.Tabs.Any(tab => tab.IsBusy))
            {
                await Task.WhenAll(main.Tabs.Select(tab => tab.WaitForQuietCommandAsync()));
            }

            busy = main.Tabs.Where(tab => tab.IsBusy).ToList();
            if (busy.Count > 0)
            {
                if (!await _confirmation.OperationsAsync(busy, wholeWindow: true))
                {
                    return Result.Cancelled;
                }
            }
            else
            {
                if (await HasNewQuietFailureAsync(failuresAtStart))
                {
                    return Result.Cancelled;
                }

                if (!emergency && main.ConfirmClose)
                {
                    var answer = await _confirmation.WindowAsync();
                    if (!answer.Confirmed)
                    {
                        return Result.Cancelled;
                    }

                    if (answer.OptionChecked)
                    {
                        main.TurnOffCloseQuestion();
                    }
                }

                return Result.Ready;
            }
        }
        finally
        {
            _promptOpen = false;
        }

        operations.CloseAfterOperations = true;
        var generation = ++_generation;
        main.StatusMessage = ProgressStopText.WaitingForClose;
        foreach (var tab in main.Tabs)
        {
            tab.Progress.RequestStop();
            tab.Queued.Drop();
        }

        while (main.Tabs.Any(tab => tab.IsBusy))
        {
            await Task.WhenAll(main.Tabs.Select(tab => tab.WhenIdleAsync()));
            if (!operations.CloseAfterOperations || generation != _generation)
            {
                return Result.Ignored;
            }
        }

        if (await HasNewQuietFailureAsync(failuresAtStart))
        {
            KeepWindowOpen();
            return Result.Cancelled;
        }

        await ShowUnreadLossErrorsAsync(busy);
        return generation == _generation ? Result.Ready : Result.Ignored;
    }

    public async Task TabAsync(RepoTabViewModel tab)
    {
        if (!_closingTabs.Add(tab))
        {
            return;
        }

        try
        {
            var failuresAtStart = operations.QuietFailures;
            var idle = await tab.WaitForQuietCommandAsync();
            if (idle)
            {
                if (await HasNewQuietFailureAsync(failuresAtStart))
                {
                    return;
                }

                if (main.ConfirmCloseTab)
                {
                    var answer = await _confirmation.TabAsync(tab.Title);
                    if (!answer.Confirmed)
                    {
                        return;
                    }

                    if (answer.OptionChecked)
                    {
                        main.TurnOffCloseTabQuestion();
                    }
                }

                idle = await tab.WaitForQuietCommandAsync();
            }

            if (!idle)
            {
                if (!await _confirmation.OperationsAsync([tab], wholeWindow: false))
                {
                    return;
                }

                tab.Progress.IsClosing = true;
                tab.Progress.RequestStop();
                tab.Queued.Drop();
                await tab.WhenIdleAsync();
                await ShowUnreadLossErrorsAsync([tab]);
            }

            if (main.Tabs.Contains(tab))
            {
                main.CloseTab(tab);
            }
        }
        finally
        {
            _closingTabs.Remove(tab);
        }
    }

    private void KeepWindowOpen()
    {
        operations.CloseAfterOperations = false;
        main.StatusMessage = string.Empty;
        foreach (var tab in main.Tabs.Where(tab => !tab.Progress.IsClosing))
        {
            tab.Queued.AcceptAgain();
        }
    }

    private async Task ShowUnreadLossErrorsAsync(IEnumerable<RepoTabViewModel> tabs)
    {
        foreach (var tab in tabs)
        {
            if (tab.UnreadLossError is { } error)
            {
                await dialogs.ShowErrorAsync(tab.Progress.Title, error);
            }
        }
    }

    private async Task<bool> HasNewQuietFailureAsync(int failuresAtStart)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.PostInBackground(() => completed.SetResult());
        await completed.Task;
        return operations.QuietFailures != failuresAtStart;
    }
}
