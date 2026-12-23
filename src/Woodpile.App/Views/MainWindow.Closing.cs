using Avalonia.Controls;
using Avalonia.Threading;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private bool _closeAfterOperations;
    private bool _closeConfirmed;
    private bool _closePromptOpen;
    private int _closeGeneration;
    private int _quietFailures;

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_closeConfirmed
            && e.CloseReason != WindowCloseReason.OSShutdown
            && DataContext is MainWindowViewModel viewModel)
        {
            if (viewModel.Tabs.Any(tab => tab.IsBusy))
            {
                e.Cancel = true;
                if (_closeAfterOperations)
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
        }

        _settingsDialog?.Close();
        _browserWindows?.CloseAll();
        if (DataContext is MainWindowViewModel closingViewModel)
        {
            foreach (var tab in closingViewModel.Tabs)
            {
                tab.FlushCommitDraft();
            }
        }

        if (!_skipSessionSaveOnClose)
        {
            SaveSessionState();
        }
    }

    private async Task CloseWhenIdleAsync(MainWindowViewModel viewModel)
    {
        List<RepoTabViewModel> busy;
        var failuresAtStart = _quietFailures;
        _closePromptOpen = true;
        try
        {
            await Task.WhenAll(viewModel.Tabs.Select(tab => tab.WaitForQuietCommandAsync()));
            busy = viewModel.Tabs.Where(tab => tab.IsBusy).ToList();
            if (busy.Count > 0 && !await ConfirmCloseAsync(busy, wholeWindow: true))
            {
                return;
            }
        }
        finally
        {
            _closePromptOpen = false;
        }

        if (busy.Count == 0)
        {
            if (!await HasNewQuietFailureAsync(failuresAtStart))
            {
                Close();
            }

            return;
        }

        _closeAfterOperations = true;
        var generation = ++_closeGeneration;
        viewModel.StatusMessage = ProgressStopText.WaitingForClose;
        foreach (var tab in busy)
        {
            tab.Progress.RequestStop();
        }

        while (viewModel.Tabs.Any(tab => tab.IsBusy))
        {
            await Task.WhenAll(viewModel.Tabs.Select(tab => tab.WhenIdleAsync()));
            if (!_closeAfterOperations || generation != _closeGeneration)
            {
                return;
            }
        }

        if (await HasNewQuietFailureAsync(failuresAtStart))
        {
            _closeAfterOperations = false;
            viewModel.StatusMessage = string.Empty;
            return;
        }

        _closeConfirmed = true;
        Close();
    }

    /// <summary>True when a quiet command failed during the wait. The window stays open to show its error.</summary>
    private async Task<bool> HasNewQuietFailureAsync(int failuresAtStart)
    {
        // The tab is idle before the error reaches RunQuietAsync.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        return _quietFailures != failuresAtStart;
    }

    private Task<bool> ConfirmCloseAsync(IReadOnlyList<RepoTabViewModel> busy, bool wholeWindow)
    {
        // A command without a progress sheet leaves the title of the last sheet there.
        List<(string Operation, string Tab, ProgressKind Kind)> running = busy
            .Select(tab => tab.Progress.IsRunning
                ? (tab.Progress.Title, tab.Title, tab.Progress.Kind)
                : (string.Empty, tab.Title, ProgressKind.Local))
            .ToList();
        var prompt = ProgressStopText.ForClose(running, wholeWindow);
        return new ConfirmDialog(
            prompt.Title,
            prompt.Question,
            prompt.Detail,
            prompt.ConfirmText,
            dangerous: running.All(item => item.Kind == ProgressKind.Network)).ShowDialog<bool>(this);
    }

    private async Task OfferCancelPendingCloseAsync()
    {
        _closePromptOpen = true;
        try
        {
            var cancelClose = await new ConfirmDialog(
                "Close Woodpile",
                "Woodpile closes when git finishes.",
                "Cancel the close to keep working. The running commands still stop after their current step.",
                "Don't close",
                dangerous: false).ShowDialog<bool>(this);
            if (cancelClose && _closeAfterOperations)
            {
                _closeAfterOperations = false;
                _closeGeneration++;
                if (DataContext is MainWindowViewModel viewModel)
                {
                    viewModel.StatusMessage = string.Empty;
                }
            }
        }
        finally
        {
            _closePromptOpen = false;
        }
    }

    private async Task RequestCloseTabAsync(MainWindowViewModel viewModel, RepoTabViewModel tab)
    {
        if (!await tab.WaitForQuietCommandAsync())
        {
            if (!await ConfirmCloseAsync([tab], wholeWindow: false))
            {
                return;
            }

            tab.Progress.IsClosing = true;
            tab.Progress.RequestStop();
            await tab.WhenIdleAsync();
        }

        if (viewModel.Tabs.Contains(tab))
        {
            viewModel.CloseTab(tab);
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
