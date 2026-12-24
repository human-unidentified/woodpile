namespace Woodpile.App.ViewModels;

/// <summary>
/// Lets one command of a tab at a time read the repository and open its dialog. A second click during the read opens
/// nothing, but it turns the busy sign of the tab on. Use it on the UI thread.
/// </summary>
public sealed class DialogCommandGate(Action<bool> showBusy)
{
    // It follows the command through its awaits, so only that command sees its own value.
    private readonly AsyncLocal<object?> _own = new();
    private object? _current;

    // For the window tests: the last command that got the gate. It is done when its dialog is closed too.
    internal Task LastCommand { get; private set; } = Task.CompletedTask;

    public async Task RunAsync(Func<Task> command)
    {
        if (_current is not null)
        {
            showBusy(true);
            return;
        }

        var current = new object();
        _current = current;
        _own.Value = current;
        try
        {
            await (LastCommand = command());
        }
        finally
        {
            ReleaseOwn();
        }
    }

    public void DialogOpens() => showBusy(false);

    /// <summary>Git starts. It does nothing when the caller does not run in the command that has the gate now.</summary>
    public void ReleaseOwn()
    {
        if (_current is not null && ReferenceEquals(_current, _own.Value))
        {
            Release();
        }
    }

    /// <summary>The tab closed.</summary>
    public void Release()
    {
        _current = null;
        showBusy(false);
    }
}
