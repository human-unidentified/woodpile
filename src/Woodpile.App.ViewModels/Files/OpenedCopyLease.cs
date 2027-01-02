namespace Woodpile.App.ViewModels;

/// <summary>
/// Protects one opened copy from cleanup while it is being prepared and after the shell starts reading it.
/// </summary>
public sealed class OpenedCopyLease : IDisposable
{
    private readonly OpenedCopyStore _store;
    private readonly string _folder;
    private int _marked;
    private int _disposed;

    internal OpenedCopyLease(OpenedCopyStore store, string folder)
    {
        _store = store;
        _folder = folder;
    }

    /// <summary>Keeps the copy protected for the launch grace period after the shell was started.</summary>
    public void MarkLaunched() => MarkLaunched(_store.ClockNow);

    public void MarkLaunched(DateTimeOffset launchedAt)
    {
        if (Volatile.Read(ref _disposed) == 0 && Interlocked.Exchange(ref _marked, 1) == 0)
        {
            _store.MarkLaunched(_folder, launchedAt);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0 && Volatile.Read(ref _marked) == 0)
        {
            _store.ReleasePending(_folder);
        }
    }
}
