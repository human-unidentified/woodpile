using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Woodpile.Tests.Fixtures;

internal sealed class ShellPidProbe
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(30);

    private readonly string _pidPath;
    private readonly string _releasePath;
    private int _pid;
    private DateTime _startTime;

    public ShellPidProbe(string folder)
    {
        _pidPath = Path.Combine(folder, "pid");
        _releasePath = Path.Combine(folder, "release");
    }

    public static string Alias(string name, string command)
    {
        return $"alias.{name}=!if [ -r /proc/$$/winpid ]; then cat /proc/$$/winpid > pid; else echo $$ > pid; fi; " +
            $"while [ -f pid ] && [ ! -f release ]; do sleep 0.05; done; {command}";
    }

    /// <summary>A command that never ends by itself. It ends with the folder of the test, so a missed kill leaves no process.</summary>
    public const string Block = "while [ -f pid ]; do sleep 0.05; done";

    /// <summary>Fails when the run needs the end of a command that never ends.</summary>
    public static Task WaitForEndAsync(Task run) => run.WaitAsync(EndLimit);

    public async Task WaitForProcessAsync()
    {
        var deadline = DateTime.UtcNow.Add(Timeout);
        while (true)
        {
            var pid = TryReadPid(out var error);
            if (pid is not null)
            {
                Start(pid.Value);
                return;
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException($"The helper shell did not write a valid PID file: {error}");
            }

            await Task.Delay(10);
        }
    }

    public void Release() => File.WriteAllText(_releasePath, string.Empty);

    public async Task WaitForExitAsync()
    {
        var deadline = DateTime.UtcNow.Add(Timeout);
        Win32Exception? lastError = null;
        while (true)
        {
            try
            {
                using var process = Process.GetProcessById(_pid);
                if (process.HasExited || process.StartTime != _startTime)
                {
                    return;
                }
            }
            catch (ArgumentException)
            {
                return;
            }
            catch (InvalidOperationException)
            {
                return;
            }
            catch (Win32Exception exception)
            {
                // A process that is still exiting can deny a query handle for a moment.
                lastError = exception;
            }

            if (DateTime.UtcNow >= deadline)
            {
                var detail = lastError is null ? "is still alive." : $"is still present: {lastError.Message}";
                throw new TimeoutException($"Process {_pid} {detail}");
            }

            await Task.Delay(10);
        }
    }

    private int? TryReadPid(out string? error)
    {
        error = null;
        if (!File.Exists(_pidPath))
        {
            return null;
        }

        string text;
        try
        {
            text = File.ReadAllText(_pidPath).Trim();
        }
        catch (IOException exception)
        {
            error = exception.Message;
            return null;
        }

        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid <= 0)
        {
            error = $"invalid content '{text}'";
            return null;
        }

        return pid;
    }

    private void Start(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.HasExited)
            {
                throw new InvalidOperationException($"The helper shell process {pid} has already exited.");
            }

            _pid = pid;
            _startTime = process.StartTime;
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException($"The helper shell wrote PID {pid}, but no such process is running.", exception);
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"The helper shell wrote PID {pid}, but the process cannot be queried: {exception.Message}", exception);
        }
    }
}
