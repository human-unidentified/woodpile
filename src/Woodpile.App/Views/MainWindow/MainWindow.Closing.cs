using Avalonia.Controls;
using Avalonia.Threading;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Flows;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private bool _closeConfirmed;
    private bool _emergencyCloseRequested;

    /// <summary>Not null when Woodpile must start again after this window closes.</summary>
    public StartMode? RestartMode { get; private set; }

    /// <summary>Closes after a crash dialog. Running operations still require confirmation.</summary>
    public void CloseAfterError(StartMode? restartMode)
    {
        RestartMode = restartMode;
        _emergencyCloseRequested = true;
        Close();
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_closeConfirmed
            && e.CloseReason != WindowCloseReason.OSShutdown
            && DataContext is MainWindowViewModel viewModel)
        {
            e.Cancel = true;
            Dispatcher.UIThread.Post(async () => await RunUiAsync(() => RequestWindowCloseAsync(viewModel), "Close"));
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
        _commitWindows?.CloseAll();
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

    private async Task RequestWindowCloseAsync(MainWindowViewModel viewModel)
    {
        if (_closeConfirmed || !IsVisible)
        {
            return;
        }

        var result = await viewModel.Closing.WindowAsync(_emergencyCloseRequested);
        if (result == CloseFlow.Result.Cancelled)
        {
            RestartMode = null;
            _emergencyCloseRequested = false;
        }
        else if (result == CloseFlow.Result.Ready && IsVisible)
        {
            _closeConfirmed = !viewModel.Tabs.Any(tab => tab.IsBusy);
            Close();
        }
    }

    private async Task CloseAfterAutoFetchAsync(MainWindowViewModel viewModel)
    {
        await viewModel.StopAutoFetchAsync();
        Close();
    }

    internal static Task RequestCloseTabAsync(MainWindowViewModel viewModel, RepoTabViewModel tab) =>
        viewModel.Closing.TabAsync(tab);

    private static Task CloseActiveTabAsync(MainWindowViewModel viewModel) =>
        viewModel.ActiveTab is { } tab ? viewModel.Closing.TabAsync(tab) : Task.CompletedTask;
}
