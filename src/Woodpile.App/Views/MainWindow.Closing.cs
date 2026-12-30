using Avalonia.Controls;
using Avalonia.Threading;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private bool _closeConfirmed;
    private bool _closePromptOpen;
    private int _closeGeneration;
    private readonly HashSet<RepoTabViewModel> _closingTabs = [];

    /// <summary>Not null when Woodpile must start again after this window closes.</summary>
    public StartMode? RestartMode { get; private set; }

    /// <summary>Closes the window as the user does. A cancelled close also cancels the restart.</summary>
    /// <param name="restartMode">Null for a close with no restart.</param>
    public void CloseAfterError(StartMode? restartMode)
    {
        RestartMode = restartMode;
        Close();
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_closeConfirmed
            && e.CloseReason != WindowCloseReason.OSShutdown
            && DataContext is MainWindowViewModel viewModel)
        {
            if (viewModel.Tabs.Any(tab => tab.IsBusy))
            {
                e.Cancel = true;
                if (Operations.CloseAfterOperations)
                {
                    viewModel.StatusMessage = ProgressStopText.WaitingForClose;
                    if (!_closePromptOpen)
                    {
                        Dispatcher.UIThread.Post(async () => await RunUiAsync(OfferCancelPendingCloseAsync, "Close"));
                    }
                }
                else if (!_closePromptOpen)
                {
                    Dispatcher.UIThread.Post(async () => await RunUiAsync(() => CloseWhenIdleAsync(viewModel), "Close"));
                }

                return;
            }

            e.Cancel = true;
            if (!_closePromptOpen)
            {
                Dispatcher.UIThread.Post(async () => await RunUiAsync(() => ConfirmIdleCloseAsync(viewModel), "Close"));
            }

            return;
        }

        if (RestartMode is not null
            && e.CloseReason != WindowCloseReason.OSShutdown
            && DataContext is MainWindowViewModel { IsAutoFetchRunning: true } fetching)
        {
            e.Cancel = true;
            Dispatcher.UIThread.Post(async () => await RunUiAsync(() => CloseAfterAutoFetchAsync(fetching), "Restart"));
            return;
        }

        _settingsDialog?.Close();
        _browserWindows?.CloseAll();
        if (DataContext is MainWindowViewModel closingViewModel)
        {
            foreach (var tab in closingViewModel.Tabs)
            {
                tab.Drafts.Flush();
            }
        }

        if (!_skipSessionSaveOnClose)
        {
            SaveSessionState();
        }
    }

    private async Task ConfirmIdleCloseAsync(MainWindowViewModel viewModel)
    {
        if (_closePromptOpen || _closeConfirmed || !IsVisible)
        {
            return;
        }

        _closePromptOpen = true;
        bool confirmed;
        try
        {
            confirmed = await new ConfirmDialog(
                "Close Woodpile", "Close Woodpile and its open windows?", null, "Close", dangerous: true).ShowDialog<bool>(this);
        }
        finally
        {
            _closePromptOpen = false;
        }

        if (!confirmed)
        {
            RestartMode = null;
            return;
        }

        if (!viewModel.Tabs.Any(tab => tab.IsBusy))
        {
            _closeConfirmed = true;
        }

        Close();
    }

    // A close leaves a running auto-fetch alone, but the new process must not meet it.
    private async Task CloseAfterAutoFetchAsync(MainWindowViewModel viewModel)
    {
        await viewModel.StopAutoFetchAsync();
        Close();
    }

    private async Task CloseWhenIdleAsync(MainWindowViewModel viewModel)
    {
        // A second close of the window while this one runs must not ask and show errors again.
        if (_closePromptOpen)
        {
            return;
        }

        List<RepoTabViewModel> busy;
        var failuresAtStart = Operations.QuietFailures;
        _closePromptOpen = true;
        try
        {
            await Task.WhenAll(viewModel.Tabs.Select(tab => tab.WaitForQuietCommandAsync()));
            busy = viewModel.Tabs.Where(tab => tab.IsBusy).ToList();
            if (busy.Count > 0 && !await ConfirmCloseAsync(busy, wholeWindow: true))
            {
                RestartMode = null;
                return;
            }
        }
        finally
        {
            _closePromptOpen = false;
        }

        if (busy.Count == 0)
        {
            if (await HasNewQuietFailureAsync(failuresAtStart))
            {
                RestartMode = null;
                return;
            }

            Close();
            return;
        }

        Operations.CloseAfterOperations = true;
        var generation = ++_closeGeneration;
        viewModel.StatusMessage = ProgressStopText.WaitingForClose;
        foreach (var tab in viewModel.Tabs)
        {
            tab.Progress.RequestStop();
            tab.Queued.Drop();
        }

        while (viewModel.Tabs.Any(tab => tab.IsBusy))
        {
            await Task.WhenAll(viewModel.Tabs.Select(tab => tab.WhenIdleAsync()));
            if (!Operations.CloseAfterOperations || generation != _closeGeneration)
            {
                return;
            }
        }

        if (await HasNewQuietFailureAsync(failuresAtStart))
        {
            KeepWindowOpen(viewModel);
            return;
        }

        await ShowUnreadDiscardErrorsAsync(busy);
        if (generation != _closeGeneration)
        {
            return;
        }

        _closeConfirmed = true;
        Close();
    }

    private void KeepWindowOpen(MainWindowViewModel viewModel)
    {
        Operations.CloseAfterOperations = false;
        RestartMode = null;
        viewModel.StatusMessage = string.Empty;
        foreach (var tab in viewModel.Tabs.Where(tab => !tab.Progress.IsClosing))
        {
            tab.Queued.AcceptAgain();
        }
    }

    private async Task ShowUnreadDiscardErrorsAsync(IEnumerable<RepoTabViewModel> tabs)
    {
        foreach (var tab in tabs)
        {
            if (tab.UnreadDiscardError is { } error)
            {
                await new ErrorDialog(tab.Progress.Title, error).ShowDialog(this);
            }
        }
    }

    /// <summary>True when a quiet command failed during the wait. The window stays open to show its error.</summary>
    private async Task<bool> HasNewQuietFailureAsync(int failuresAtStart)
    {
        // The tab is idle before the error reaches RunQuietAsync.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        return Operations.QuietFailures != failuresAtStart;
    }

    private Task<bool> ConfirmCloseAsync(IReadOnlyList<RepoTabViewModel> busy, bool wholeWindow)
    {
        // A command without a progress sheet leaves the title of the last sheet there.
        List<(string Operation, string Tab, ProgressKind Kind)> running = busy
            .Where(tab => !tab.IsOnlyQueued)
            .Select(tab => tab.Progress.IsRunning
                ? (tab.Progress.Title, tab.Title, tab.Progress.Kind)
                : (string.Empty, tab.Title, ProgressKind.Local))
            .ToList();
        var waiting = busy.Where(tab => tab.Queued.Count > 0).Select(tab => tab.Title).ToList();
        var prompt = ProgressStopText.ForClose(running, wholeWindow, waiting);
        return new ConfirmDialog(
            prompt.Title,
            prompt.Question,
            prompt.Detail,
            prompt.ConfirmText,
            dangerous: true).ShowDialog<bool>(this);
    }

    private async Task OfferCancelPendingCloseAsync()
    {
        if (_closePromptOpen)
        {
            return;
        }

        _closePromptOpen = true;
        try
        {
            var cancelClose = await new ConfirmDialog(
                "Close Woodpile",
                "Woodpile closes when git finishes.",
                "Cancel the close to keep working. The running commands still stop after their current step.",
                "Don't close",
                dangerous: false).ShowDialog<bool>(this);
            if (cancelClose && Operations.CloseAfterOperations)
            {
                _closeGeneration++;
                KeepWindowOpen((MainWindowViewModel)DataContext!);
            }
        }
        finally
        {
            _closePromptOpen = false;
        }
    }

    private async Task RequestCloseTabAsync(MainWindowViewModel viewModel, RepoTabViewModel tab)
    {
        // A double click on the close button must not ask twice and show the same error twice.
        if (!_closingTabs.Add(tab))
        {
            return;
        }

        try
        {
            var failuresAtStart = Operations.QuietFailures;
            var idle = await tab.WaitForQuietCommandAsync();
            if (idle)
            {
                if (await HasNewQuietFailureAsync(failuresAtStart))
                {
                    return;
                }

                if (!await new ConfirmDialog(
                    "Close tab", "Close this repository tab?", tab.Title, "Close tab", dangerous: true).ShowDialog<bool>(this))
                {
                    return;
                }

                idle = await tab.WaitForQuietCommandAsync();
            }

            if (!idle)
            {
                if (!await ConfirmCloseAsync([tab], wholeWindow: false))
                {
                    return;
                }

                tab.Progress.IsClosing = true;
                tab.Progress.RequestStop();
                tab.Queued.Drop();
                await tab.WhenIdleAsync();
                await ShowUnreadDiscardErrorsAsync([tab]);
            }
            if (viewModel.Tabs.Contains(tab))
            {
                viewModel.CloseTab(tab);
            }
        }
        finally
        {
            _closingTabs.Remove(tab);
        }
    }

    private async Task CloseActiveTabAsync(MainWindowViewModel viewModel)
    {
        if (viewModel.ActiveTab is { } tab)
        {
            await RequestCloseTabAsync(viewModel, tab);
        }
    }
}
