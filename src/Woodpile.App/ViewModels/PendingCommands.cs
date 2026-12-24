namespace Woodpile.App.ViewModels;

/// <summary>Counts the write commands of a tab, also the ones that wait in the queue. Use it on the UI thread.</summary>
public sealed class PendingCommands
{
    private int _count;
    private TaskCompletionSource _idle = new();

    public PendingCommands() => _idle.SetResult();

    public int Count => _count;

    public bool IsBusy => _count > 0;

    public Task WhenIdleAsync() => _idle.Task;

    /// <returns>Dispose it when git and the files are in their final state.</returns>
    public IDisposable Begin()
    {
        if (_count++ == 0)
        {
            _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        return new Command(this);
    }

    private void End()
    {
        if (--_count == 0)
        {
            _idle.SetResult();
        }
    }

    private sealed class Command(PendingCommands owner) : IDisposable
    {
        private PendingCommands? _owner = owner;

        public void Dispose()
        {
            var current = _owner;
            _owner = null;
            current?.End();
        }
    }
}
