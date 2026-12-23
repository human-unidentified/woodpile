using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.Git.Running;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private async Task<string?> RunProgressCommandAsync(
        RepoTabViewModel tab,
        string title,
        Func<Action<string>, CancellationToken, Task<string?>> action,
        string? detail = null,
        bool closeOnSuccess = false,
        ProgressKind kind = ProgressKind.Local)
    {
        if (_closeAfterOperations)
        {
            return "Woodpile is closing.";
        }

        var progress = tab.Progress;
        if (progress.IsRunning)
        {
            return "Another operation is already running.";
        }

        var viewModel = DataContext as MainWindowViewModel;
        progress.ShowOutput = viewModel?.ShowFullOutput ?? false;
        progress.Begin(title, detail ?? string.Empty, kind);
        string? error = null;
        var cancelled = false;
        try
        {
            error = await action(progress.Append, progress.Cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            error = progress.StopRequested && kind != ProgressKind.Network
                ? ProgressStopText.StoppedMessage
                : "Operation cancelled.";
        }
        catch (GitException exception)
        {
            error = FormatError(exception);
        }
        catch (Exception exception)
        {
            (Application.Current as App)?.LogCritical(title, exception);
            error = exception.Message;
        }
        finally
        {
            if (progress.StopRequested && error is null)
            {
                progress.Append("Stop requested. Git finished the current command.\n");
            }

            progress.Complete(error);
            if (!string.IsNullOrEmpty(error))
            {
                progress.Title = cancelled ? CancelledProgressTitle(title) : FailedProgressTitle(title);
            }
            else if (progress.StopRequested && kind != ProgressKind.Network)
            {
                progress.Detail = ProgressStopText.StoppedAfterStep;
            }
        }

        if (string.IsNullOrEmpty(error) && !progress.StopRequested && (!progress.ShowOutput || closeOnSuccess))
        {
            progress.Dismiss();
        }

        if (progress.StopRequested && kind != ProgressKind.Network)
        {
            await OfferRecoveryAfterStopAsync(tab, kind, cancelled);
        }

        return error;
    }

    private async Task OfferRecoveryAfterStopAsync(RepoTabViewModel tab, ProgressKind kind, bool stoppedBeforeStart)
    {
        if (_closeAfterOperations || tab.Progress.IsClosing)
        {
            return;
        }

        if (tab.CanAbortOperation)
        {
            await ConfirmAndAbortOperationAsync(tab);
        }
        else if (kind == ProgressKind.Rewrite && !stoppedBeforeStart && DataContext is MainWindowViewModel statusViewModel)
        {
            statusViewModel.StatusMessage = "Git finished. To undo, restore the backup in Actions > Backups….";
        }
    }

    private async Task RequestProgressStopAsync(RepoTabViewModel tab)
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

    private static string CancelledProgressTitle(string title)
    {
        var failed = FailedProgressTitle(title);
        return failed.EndsWith(" failed", StringComparison.Ordinal)
            ? failed[..^" failed".Length] + " cancelled"
            : failed;
    }

    private static string FailedProgressTitle(string title) => title switch
    {
        "Pushing" => "Push failed",
        "Pulling" => "Pull failed",
        "Fetching" => "Fetch failed",
        "Committing" => "Commit failed",
        _ => title.EndsWith(" failed", StringComparison.OrdinalIgnoreCase) ? title : $"{title} failed",
    };

    private void OnProgressOverlaySizeChanged(object? sender, SizeChangedEventArgs e)
    {
        ProgressCard.Width = ProgressSheetWidth.For(e.NewSize.Width);
    }

    private void OnProgressOverlayPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != IsVisibleProperty)
        {
            return;
        }

        if (ProgressOverlay.IsVisible)
        {
            var focused = GetFocusedControl();
            if (focused is not null && !IsWithin(focused, ProgressOverlay))
            {
                _focusBeforeProgress = focused;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (ProgressOverlay.IsVisible)
                {
                    (ProgressCancelButton.IsVisible ? ProgressCancelButton : ProgressCloseButton).Focus();
                }
            });
            return;
        }

        var target = _focusBeforeProgress;
        _focusBeforeProgress = null;
        if (target is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (target.IsEffectivelyEnabled && target.IsEffectivelyVisible)
            {
                target.Focus();
            }
        });
    }

    private void OnProgressCancelButtonPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != IsVisibleProperty || ProgressCancelButton.IsVisible || !ProgressCancelButton.IsFocused)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (ProgressOverlay.IsVisible)
            {
                ProgressCloseButton.Focus();
            }
        });
    }

    private void ScrollProgressLogToEndOnLayout()
    {
        if (!_scrollProgressLogToEnd || !ProgressLogBox.IsVisible)
        {
            return;
        }

        var scrollViewer = ProgressLogBox.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (scrollViewer is null || scrollViewer.Extent.Height <= 0)
        {
            return;
        }

        var maxOffset = Math.Max(0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
        if (Math.Abs(scrollViewer.Offset.Y - maxOffset) > 0.5)
        {
            scrollViewer.Offset = new Vector(scrollViewer.Offset.X, maxOffset);
        }

        _scrollProgressLogToEnd = false;
    }

    private async void OnProgressCopyOutputClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await CopyTextAsync(tab.Progress.Log);
            }
        }, "Copy output");
    }

    private async void OnProgressCancelClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await RequestProgressStopAsync(tab);
            }
        }, "Stop operation");
    }

    private void OnProgressCloseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.Progress.Dismiss();
        }
    }

    private void OnProgressShowOutputChanged(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { Progress: { } progress }
            && sender is CheckBox checkBox)
        {
            // On an error the output is shown automatically; do not store that as the user preference.
            if (progress.HasError)
            {
                return;
            }

            var value = checkBox.IsChecked == true;
            if (value == viewModel.ShowFullOutput)
            {
                return;
            }

            viewModel.ShowFullOutput = value;
            viewModel.PersistPreferences();
        }
    }

    private async Task RunQuietAsync(RepoTabViewModel tab, string title, Func<CancellationToken, Task> action)
    {
        if (_closeAfterOperations)
        {
            return;
        }

        var status = $"{title}…";
        var version = ++_quietStatusVersion;
        if (DataContext is MainWindowViewModel viewModel && ReferenceEquals(viewModel.ActiveTab, tab))
        {
            viewModel.StatusMessage = status;
        }

        try
        {
            await action(CancellationToken.None);
        }
        catch (GitException exception)
        {
            _quietFailures++;
            await RefreshAfterQuietErrorAsync(tab);
            await new ErrorDialog($"{title} failed", FormatError(exception)).ShowDialog(this);
        }
        catch (Exception exception)
        {
            _quietFailures++;
            (Application.Current as App)?.LogCritical(title, exception);
            await RefreshAfterQuietErrorAsync(tab);
            await new ErrorDialog($"{title} failed", exception.Message).ShowDialog(this);
        }
        finally
        {
            if (version == _quietStatusVersion
                && DataContext is MainWindowViewModel currentViewModel
                && currentViewModel.StatusMessage == status)
            {
                currentViewModel.StatusMessage = string.Empty;
            }
        }
    }

    private static async Task RefreshAfterQuietErrorAsync(RepoTabViewModel tab)
    {
        try
        {
            await tab.RefreshStatusAsync();
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }
}
