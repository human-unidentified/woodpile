using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private OperationRunner Operations => ((MainWindowViewModel)DataContext!).Operations;

    private Task<string?> RunProgressCommandAsync(
        RepoTabViewModel tab,
        ProgressTitle title,
        Func<Action<string>, CancellationToken, Task<string?>> action,
        string? detail = null,
        bool closeOnSuccess = false,
        ProgressKind kind = ProgressKind.Local) =>
        Operations.RunAsync(tab, title, action, detail, closeOnSuccess, kind);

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

            Dispatcher.UIThread.Post(() => FocusWhenNoDialog(() =>
            {
                if (ProgressOverlay.IsVisible)
                {
                    (ProgressCancelButton.IsVisible ? ProgressCancelButton : ProgressCloseButton).Focus();
                }
            }));
            return;
        }

        var target = _focusBeforeProgress;
        _focusBeforeProgress = null;
        if (target is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => FocusWhenNoDialog(() =>
        {
            // The sheet of the next command can be open already. It gives the focus back when it closes.
            if (ProgressOverlay.IsVisible)
            {
                _focusBeforeProgress ??= target;
            }
            else if (target.IsEffectivelyEnabled && target.IsEffectivelyVisible)
            {
                target.Focus();
            }
        }));
    }

    private void FocusWhenNoDialog(Action focus)
    {
        // The modal dialog has the keyboard. A focus call in this window takes it away.
        if (OwnedWindows.FirstOrDefault() is { } dialog)
        {
            dialog.Closed += (_, _) => Dispatcher.UIThread.Post(() => FocusWhenNoDialog(focus));
            return;
        }

        focus();
    }

    private void OnProgressCancelButtonPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != IsVisibleProperty || ProgressCancelButton.IsVisible || !ProgressCancelButton.IsFocused)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => FocusWhenNoDialog(() =>
        {
            if (ProgressOverlay.IsVisible)
            {
                ProgressCloseButton.Focus();
            }
        }));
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

    internal Task RunQuietAsync(RepoTabViewModel tab, string title, Func<CancellationToken, Task> action) =>
        Operations.RunQuietAsync(tab, title, action);
}
