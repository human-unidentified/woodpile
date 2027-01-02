using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.App.ViewModels;

/// <summary>Saves the unsaved work of one tab in the background. It never asks or shows anything.</summary>
public sealed class AutoSnapshot
{
    private const int MaxAttempts = 12;

    private readonly RepoSession _session;
    private readonly AutoFetchCoordinator _coordinator;
    private readonly FileLog? _log;
    private readonly SnapshotOps _snapshots;
    private readonly IUiTimer _timer;
    private SnapshotPreferences? _preferences;
    private bool _isRunning;
    private string? _lastState;

    /// <param name="lifetime">Cancelled when the tab closes.</param>
    public AutoSnapshot(RepoSession session, AutoFetchCoordinator coordinator, IUiDispatcher ui, FileLog? log, CancellationToken lifetime)
    {
        _session = session;
        _coordinator = coordinator;
        _log = log;
        _snapshots = new SnapshotOps(session.Runner);
        _timer = ui.CreateTimer(
            TimeSpan.FromMinutes(SnapshotPreferences.Default.AutoMinutes),
            () => ui.Observe(
                _preferences is { AutoMinutes: > 0 } preferences ? RunAsync(preferences, lifetime) : Task.CompletedTask,
                "Auto snapshot"));
    }

    // A test replaces the wait, so that the number of tries does not depend on the speed of the machine.
    internal Func<CancellationToken, Task> WaitForRetry { get; init; } = token => Task.Delay(TimeSpan.FromSeconds(10), token);

    /// <summary>Starts or stops the timer.</summary>
    public void Use(SnapshotPreferences preferences)
    {
        // Each edit in the settings dialog calls this, and a restart of the timer would delay the next snapshot.
        if (preferences == _preferences)
        {
            return;
        }

        _preferences = preferences;
        _timer.Stop();
        if (preferences.AutoMinutes > 0)
        {
            _timer.Interval = TimeSpan.FromMinutes(preferences.AutoMinutes);
            _timer.Start();
        }
    }

    public void Stop() => _timer.Stop();

    internal async Task RunAsync(SnapshotPreferences preferences, CancellationToken cancellationToken)
    {
        if (_isRunning)
        {
            return;
        }

        _isRunning = true;
        try
        {
            // The timers of two worktrees of one repository can tick together, and both use one queue.
            for (var attempt = 1; !await TryRunAsync(preferences, cancellationToken) && attempt < MaxAttempts; attempt++)
            {
                await WaitForRetry(cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _log?.Error("app", $"Automatic snapshot: {exception}");
        }
        finally
        {
            _isRunning = false;
        }
    }

    /// <returns>False when another command uses the queue or stopped this snapshot.</returns>
    private async Task<bool> TryRunAsync(SnapshotPreferences preferences, CancellationToken cancellationToken)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (!_coordinator.TryBegin(_session.CommonDir, cancellation))
        {
            return false;
        }

        try
        {
            return await _session.TryRunMutatingAsync(
                token => Task.Run(() => SaveAsync(preferences, token), CancellationToken.None),
                cancellation.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            _coordinator.End(_session.CommonDir);
        }
    }

    private async Task SaveAsync(SnapshotPreferences preferences, CancellationToken cancellationToken)
    {
        var result = await _snapshots.CreateAsync(
            _session.RepoPath,
            _session.GitDir,
            SnapshotKind.Auto,
            preferences.MaxFileBytes,
            _lastState,
            cancellationToken);
        _lastState = result.State;
        if (result.Snapshot is null)
        {
            return;
        }

        var all = await _snapshots.ListAsync(_session.RepoPath, cancellationToken);
        var old = SnapshotOps.SelectOld(all, preferences.KeepDays, preferences.KeepCount, DateTimeOffset.Now);
        await _snapshots.DeleteAsync(_session.RepoPath, old, cancellationToken);
    }
}
