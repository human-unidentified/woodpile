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

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_closeConfirmed
            && e.CloseReason != WindowCloseReason.OSShutdown
            && DataContext is MainWindowViewModel viewModel)
        {
            var running = viewModel.Tabs.Where(tab => tab.Progress.IsRunning).ToList();
            if (running.Count > 0)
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
                    Dispatcher.UIThread.Post(async () => await RunUiAsync(() => CloseWhenIdleAsync(running), "Close"));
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

    private async Task CloseWhenIdleAsync(IReadOnlyList<RepoTabViewModel> running)
    {
        _closePromptOpen = true;
        try
        {
            var prompt = ProgressStopText.ForClose(
                running.Select(tab => (tab.Progress.Title, tab.Title, tab.Progress.Kind)).ToList(),
                wholeWindow: true);
            var confirm = await new ConfirmDialog(
                prompt.Title,
                prompt.Question,
                prompt.Detail,
                prompt.ConfirmText,
                dangerous: running.All(tab => tab.Progress.Kind == ProgressKind.Network)).ShowDialog<bool>(this);
            if (!confirm)
            {
                return;
            }
        }
        finally
        {
            _closePromptOpen = false;
        }

        _closeAfterOperations = true;
        var generation = ++_closeGeneration;
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.StatusMessage = ProgressStopText.WaitingForClose;
        }

        foreach (var tab in running)
        {
            tab.Progress.RequestStop();
        }

        await Task.WhenAll(running.Select(tab => tab.Progress.WhenIdleAsync()));
        if (!_closeAfterOperations || generation != _closeGeneration)
        {
            return;
        }

        _closeConfirmed = true;
        Close();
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
        if (!tab.Progress.IsRunning)
        {
            viewModel.CloseTab(tab);
            return;
        }

        var prompt = ProgressStopText.ForClose(
            [(tab.Progress.Title, tab.Title, tab.Progress.Kind)],
            wholeWindow: false);
        var confirm = await new ConfirmDialog(
            prompt.Title,
            prompt.Question,
            prompt.Detail,
            prompt.ConfirmText,
            dangerous: tab.Progress.Kind == ProgressKind.Network).ShowDialog<bool>(this);
        if (!confirm)
        {
            return;
        }

        tab.Progress.IsClosing = true;
        tab.Progress.RequestStop();
        await tab.Progress.WhenIdleAsync();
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
