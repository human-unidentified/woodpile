using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Instances;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private static readonly TimeSpan PendingFolderDelay = TimeSpan.FromMilliseconds(100);

    private WindowState _stateBeforeMinimized = WindowState.Normal;
    private bool _singleInstanceClosingOrClosed;
    private string? _pendingSingleInstanceFolder;
    private bool _singleInstanceWatcherRunning;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
        {
            var state = change.GetNewValue<WindowState>();
            if (state != WindowState.Minimized)
            {
                _stateBeforeMinimized = state;
            }
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Closing += (_, args) =>
        {
            if (!args.Cancel)
            {
                _singleInstanceClosingOrClosed = true;
            }
        };
        Closed += (_, _) => _singleInstanceClosingOrClosed = true;
    }

    /// <summary>
    /// Answers a second start: "ok" when this window took the message, null while it closes or for a message it
    /// does not know. A folder opens at once, or after the open dialog closes, so no tab changes under a question.
    /// </summary>
    internal async Task<string?> HandleSingleInstanceMessageAsync(string message, CancellationToken cancellationToken = default)
    {
        if (_singleInstanceClosingOrClosed || !SingleInstance.TryParseMessage(message, out var folderPath))
        {
            return null;
        }

        try
        {
            return await Dispatcher.UIThread.InvokeAsync(
                () => HandleSingleInstanceMessageOnUiThreadAsync(folderPath, cancellationToken));
        }
        catch (Exception exception) when (exception is OperationCanceledException or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    private Task<string?> HandleSingleInstanceMessageOnUiThreadAsync(string? folderPath, CancellationToken cancellationToken)
    {
        if (_singleInstanceClosingOrClosed
            || cancellationToken.IsCancellationRequested
            || DataContext is not MainWindowViewModel viewModel)
        {
            return Task.FromResult<string?>(null);
        }

        BringToFront();
        if (folderPath is not null)
        {
            if (TopModalDialog() is not null)
            {
                _pendingSingleInstanceFolder = folderPath;
                StartPendingFolderWatcher();
            }
            else
            {
                App.FireAndForget(viewModel.OpenRepositoryAsync(folderPath), "Open repository");
            }
        }

        return Task.FromResult<string?>("ok");
    }

    private void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = _stateBeforeMinimized;
        }

        Activate();
        TopModalDialog()?.Activate();
    }

    private DialogBase? TopModalDialog()
    {
        Window owner = this;
        DialogBase? top = null;
        while (owner.OwnedWindows.OfType<DialogBase>().LastOrDefault(dialog => dialog.IsVisible) is { } dialog)
        {
            top = dialog;
            owner = dialog;
        }

        return top;
    }

    private void StartPendingFolderWatcher()
    {
        if (_singleInstanceWatcherRunning)
        {
            return;
        }

        _singleInstanceWatcherRunning = true;
        App.FireAndForget(OpenPendingFolderWhenNoDialogAsync(), "Open repository");
    }

    private async Task OpenPendingFolderWhenNoDialogAsync()
    {
        try
        {
            while (!_singleInstanceClosingOrClosed && _pendingSingleInstanceFolder is { } folderPath)
            {
                while (!_singleInstanceClosingOrClosed && TopModalDialog() is not null)
                {
                    await Task.Delay(PendingFolderDelay);
                }

                if (_singleInstanceClosingOrClosed)
                {
                    return;
                }

                _pendingSingleInstanceFolder = null;
                if (DataContext is MainWindowViewModel viewModel)
                {
                    await viewModel.OpenRepositoryAsync(folderPath);
                }
            }
        }
        finally
        {
            _singleInstanceWatcherRunning = false;
        }
    }
}
