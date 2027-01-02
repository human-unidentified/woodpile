using Avalonia.Threading;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private OperationRunner Operations => ((MainWindowViewModel)DataContext!).Operations;

    internal Task<string?> RunProgressCommandAsync(
        RepoTabViewModel tab,
        ProgressTitle title,
        Func<Action<string>, CancellationToken, Task<string?>> action,
        string? detail = null,
        bool closeOnSuccess = false,
        ProgressKind kind = ProgressKind.Local) =>
        Operations.RunAsync(tab, title, action, detail, closeOnSuccess, kind);

    internal async Task RequestProgressStopAsync(RepoTabViewModel tab)
    {
        var progress = tab.Progress;
        if (!progress.IsRunning || progress.IsStopping)
        {
            return;
        }

        if (progress.IsQueued)
        {
            progress.Cancel();
            return;
        }

        var prompt = ProgressStopText.ForStop(progress.Kind, progress.Title, progress.HasStep);
        var dialog = new ConfirmDialog(
            prompt.Title,
            prompt.Question,
            prompt.Detail,
            prompt.ConfirmText,
            dangerous: false);
        var idle = progress.WhenIdleAsync();
        var dialogOpen = true;
        _ = idle.ContinueWith(
            _ => Dispatcher.UIThread.Post(() =>
            {
                if (dialogOpen)
                {
                    dialog.Close(false);
                }
            }),
            TaskScheduler.Default);
        bool confirm;
        try
        {
            confirm = await dialog.ShowDialog<bool>(this);
        }
        finally
        {
            dialogOpen = false;
        }

        if (confirm && !idle.IsCompleted && progress.IsRunning)
        {
            progress.RequestStop();
        }
    }

    internal void FocusWhenNoDialog(Action focus)
    {
        // The modal dialog has the keyboard. A focus call in this window takes it away.
        if (OwnedWindows.FirstOrDefault() is { } dialog)
        {
            dialog.Closed += (_, _) => Dispatcher.UIThread.Post(() => FocusWhenNoDialog(focus));
            return;
        }

        focus();
    }

    internal Task RunQuietAsync(RepoTabViewModel tab, string title, Func<CancellationToken, Task> action) =>
        Operations.RunQuietAsync(tab, title, action);
}
