using System.Diagnostics;

namespace Woodpile.Platform.Processes;

/// <summary>
/// Kills a process when the token is cancelled, on the thread pool: a kill of the process tree takes 20-30 ms, and
/// the UI thread cancels old reads on every selection change. Dispose it before the process, it waits for the kill.
/// </summary>
internal sealed class KillOnCancel : IAsyncDisposable
{
    private readonly CancellationTokenRegistration _registration;
    private Task _kill = Task.CompletedTask;

    public KillOnCancel(Process process, CancellationToken cancellationToken)
    {
        _registration = cancellationToken.Register(() => _kill = Task.Run(process.TryKill));
    }

    public async ValueTask DisposeAsync()
    {
        // Waits for a running callback, so _kill is final after this line.
        await _registration.DisposeAsync().ConfigureAwait(false);
        await _kill.ConfigureAwait(false);
    }
}
