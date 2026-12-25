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
    private readonly Queue<string> _pendingSingleInstanceFolders = new();
    private bool _singleInstanceWatcherRunning;
    private int _singleInstanceModalCount;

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
            if (IsSingleInstanceModalOpen() || _singleInstanceWatcherRunning || _pendingSingleInstanceFolders.Count > 0)
            {
                // Every accepted folder waits its turn: a second process already exited 0 on "ok".
                _pendingSingleInstanceFolders.Enqueue(folderPath);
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

    /// <summary>
    /// Marks a native modal operation that is no owned window, such as a storage-provider picker.
    /// A queued folder opens only after the scope is disposed.
    /// </summary>
    internal IDisposable BeginSingleInstanceModal()
    {
        _singleInstanceModalCount++;
        return new SingleInstanceModalScope(this);
    }

    private void EndSingleInstanceModal() => _singleInstanceModalCount--;

    private bool IsSingleInstanceModalOpen() => _singleInstanceModalCount > 0 || TopModalDialog() is not null;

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
            while (!_singleInstanceClosingOrClosed && _pendingSingleInstanceFolders.Count > 0)
            {
                while (!_singleInstanceClosingOrClosed && IsSingleInstanceModalOpen())
                {
                    await Task.Delay(PendingFolderDelay);
                }

                if (_singleInstanceClosingOrClosed)
                {
                    return;
                }

                var folderPath = _pendingSingleInstanceFolders.Dequeue();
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

    private sealed class SingleInstanceModalScope(MainWindow window) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            window.EndSingleInstanceModal();
        }
    }
}
