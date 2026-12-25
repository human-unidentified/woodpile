using System.Diagnostics;
using System.Globalization;
using Woodpile.Platform.Pipes;
using Woodpile.Platform.Processes;

namespace Woodpile.Platform.Instances;

/// <summary>
/// One window for one settings folder. The holder keeps <c>instance.lock</c> open with no sharing and, once its
/// window can take messages, writes the pipe address to <c>instance.txt</c> next to the settings file. A second
/// process reads the address and asks the first window to come to the front, with or without a folder to open.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);

    private readonly FileStream _lockStream;
    private LocalPipeServer? _server;
    private bool _disposed;

    private SingleInstance(string lockPath, string addressPath, FileStream lockStream)
    {
        LockPath = lockPath;
        AddressPath = addressPath;
        _lockStream = lockStream;
    }

    public string LockPath { get; }

    public string AddressPath { get; }

    /// <summary>Takes the lock of the folder of <paramref name="settingsPath"/>. The lock file itself is never deleted.</summary>
    public static SingleInstanceAcquireResult TryAcquire(string settingsPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPath);
        var folder = FolderOf(settingsPath);
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new SingleInstanceAcquireResult(SingleInstanceStatus.Unavailable, null, exception);
        }

        var lockPath = Path.Combine(folder, "instance.lock");
        FileStream stream;
        try
        {
            stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (UnauthorizedAccessException)
        {
            // The lock file itself can be read-only while the folder and settings.json stay writable
            // (settings save replaces the file through a temp file), so writability is not required:
            // a lock needs only share denial. Open read-only instead; publishing still writes instance.txt.
            try
            {
                stream = new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
            {
                // No lock file to deny sharing on, or no read right either: no lock is possible here.
                return new SingleInstanceAcquireResult(SingleInstanceStatus.Unavailable, null, exception);
            }
            catch (IOException)
            {
                return new SingleInstanceAcquireResult(SingleInstanceStatus.AlreadyRunning, null, null);
            }
        }
        catch (IOException)
        {
            // The lock is held. The system frees it when the holder ends, also on a crash.
            return new SingleInstanceAcquireResult(SingleInstanceStatus.AlreadyRunning, null, null);
        }

        return new SingleInstanceAcquireResult(
            SingleInstanceStatus.Acquired,
            new SingleInstance(lockPath, Path.Combine(folder, "instance.txt"), stream),
            null);
    }

    /// <summary>
    /// Starts a second process: takes the lock when it is free, or asks the first window for the folder until
    /// <paramref name="timeout"/> passes. A first window that closes answers nothing, so the loop takes its lock.
    /// </summary>
    public static async Task<SingleInstanceWaitResult> WaitForFirstInstanceAsync(
        string settingsPath,
        string? folderPath,
        TimeSpan timeout,
        Action<int>? allowForegroundWindow = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPath);
        if (timeout < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        var message = FormatMessage(folderPath);
        var watch = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var acquire = TryAcquire(settingsPath);
            switch (acquire.Status)
            {
                case SingleInstanceStatus.Acquired:
                    return new SingleInstanceWaitResult(SingleInstanceWaitStatus.Acquired, acquire.Instance, null);
                case SingleInstanceStatus.Unavailable:
                    return new SingleInstanceWaitResult(SingleInstanceWaitStatus.Unavailable, null, acquire.Error);
            }

            var remaining = timeout - watch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return new SingleInstanceWaitResult(SingleInstanceWaitStatus.NoAnswer, null, null);
            }

            // A missing or unreadable address file only means "try again soon": asking for a pipe that does not
            // exist can wait seconds, and the first window may still publish its address.
            if (await TrySendOnceAsync(settingsPath, message, remaining, allowForegroundWindow, cancellationToken)
                    .ConfigureAwait(false))
            {
                return new SingleInstanceWaitResult(SingleInstanceWaitStatus.Sent, null, null);
            }

            remaining = timeout - watch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return new SingleInstanceWaitResult(SingleInstanceWaitStatus.NoAnswer, null, null);
            }

            await Task.Delay(remaining < RetryDelay ? remaining : RetryDelay, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Reads one message of a second process. Unknown messages are refused, so two versions can meet.</summary>
    public static bool TryParseMessage(string message, out string? folderPath)
    {
        folderPath = null;
        if (string.Equals(message, "activate", StringComparison.Ordinal))
        {
            return true;
        }

        const string open = "open\0";
        if (message.StartsWith(open, StringComparison.Ordinal))
        {
            var path = message[open.Length..];
            folderPath = path.Length == 0 ? null : path;
            return true;
        }

        return false;
    }

    /// <summary>Starts answering on a pipe and writes its address for the next process. An old address goes first.</summary>
    public void Publish(Func<string, CancellationToken, Task<string?>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_server is not null)
        {
            return;
        }

        DeleteAddressFile();
        var server = new LocalPipeServer(handler);
        try
        {
            WriteAddressFile(server.PipeName, server.Token, Environment.ProcessId);
        }
        catch
        {
            server.Dispose();
            throw;
        }

        _server = server;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _server?.Dispose();
        _server = null;
        // Before the lock goes: the next holder must not publish an address that this process then deletes.
        DeleteAddressFile();
        _lockStream.Dispose();
    }

    internal static string FormatMessage(string? folderPath) =>
        folderPath is null ? "activate" : "open\0" + folderPath;

    private static async Task<bool> TrySendOnceAsync(
        string settingsPath,
        string message,
        TimeSpan remaining,
        Action<int>? allowForegroundWindow,
        CancellationToken cancellationToken)
    {
        var address = ReadAddressFile(Path.Combine(FolderOf(settingsPath), "instance.txt"));
        if (address is null)
        {
            return false;
        }

        try
        {
            allowForegroundWindow?.Invoke(address.Value.ProcessId);
        }
        catch (Exception)
        {
            // The focus call must not stop the message.
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(remaining);
        var answer = await LocalPipeClient.AskAsync(address.Value.PipeName, address.Value.Token, message, limit.Token)
            .ConfigureAwait(false);
        return string.Equals(answer, "ok", StringComparison.Ordinal);
    }

    private void WriteAddressFile(string pipeName, string token, int processId)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            Share = FileShare.Read,
            Options = FileOptions.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var stream = new FileStream(AddressPath, options);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(stream.SafeFileHandle, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        var text = $"{pipeName}\n{token}\n{processId.ToString(CultureInfo.InvariantCulture)}\n";
        stream.Write(TextEncodings.Utf8NoBom.GetBytes(text));
    }

    private void DeleteAddressFile()
    {
        try
        {
            File.Delete(AddressPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static Address? ReadAddressFile(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }

        var lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 3 || lines[0].Length == 0 || lines[1].Length == 0)
        {
            return null;
        }

        int.TryParse(lines[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var processId);
        return new Address(lines[0], lines[1], processId);
    }

    private static string FolderOf(string settingsPath)
    {
        var fullPath = Path.GetFullPath(settingsPath);
        var folder = Path.GetDirectoryName(fullPath);
        return string.IsNullOrEmpty(folder) ? Directory.GetCurrentDirectory() : folder;
    }

    private readonly record struct Address(string PipeName, string Token, int ProcessId);
}
