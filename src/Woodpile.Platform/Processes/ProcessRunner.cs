using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace Woodpile.Platform.Processes;

public sealed class ProcessRunner
{
    public async Task<ProcessResult> RunAsync(
        ProcessRequest request,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var token = request.KillOnCancel ? cancellationToken : CancellationToken.None;
        using var process = new Process { StartInfo = CreateStartInfo(request) };
        var watch = Stopwatch.StartNew();

        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start '{request.FileName}'.");
        }

        TryApplyPriority(process, request.PriorityClass);
        using var cancellationRegistration = token.Register(() => process.TryKill());

        var stdoutTask = onOutput is null
            ? process.StandardOutput.ReadToEndAsync(token)
            : ReadWithOutputAsync(process.StandardOutput, onOutput, token);
        var stderrTask = onOutput is null
            ? process.StandardError.ReadToEndAsync(token)
            : ReadWithOutputAsync(process.StandardError, onOutput, token);

        await WriteStandardInputAsync(process, request.StandardInput, token).ConfigureAwait(false);

        await process.WaitForExitAsync(token).ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        watch.Stop();

        return new ProcessResult(stdout, stderr, process.ExitCode, watch.Elapsed);
    }

    /// <summary>
    /// Copies the raw standard output bytes to <paramref name="destination"/> with no text decoding.
    /// The result has an empty standard output.
    /// </summary>
    public async Task<ProcessResult> RunToStreamAsync(
        ProcessRequest request,
        Stream destination,
        CancellationToken cancellationToken = default)
    {
        using var process = new Process { StartInfo = CreateStartInfo(request) };
        var watch = Stopwatch.StartNew();

        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start '{request.FileName}'.");
        }

        TryApplyPriority(process, request.PriorityClass);
        using var cancellationRegistration = cancellationToken.Register(() => process.TryKill());

        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        var stdinTask = WriteStandardInputAsync(process, request.StandardInput, cancellationToken);
        try
        {
            await process.StandardOutput.BaseStream.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
            await stdinTask.ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            process.TryKill();
            throw;
        }

        var stderr = await stderrTask.ConfigureAwait(false);
        watch.Stop();

        return new ProcessResult(string.Empty, stderr, process.ExitCode, watch.Elapsed);
    }

    /// <summary>
    /// Yields the standard output split at <paramref name="separator"/>. After the output ends and the
    /// process exits, calls <paramref name="onExited"/> with the exit code and standard error.
    /// An exception from <paramref name="onExited"/> reaches the caller of the enumeration.
    /// </summary>
    public async IAsyncEnumerable<string> StreamAsync(
        ProcessRequest request,
        char separator,
        Action<ProcessResult>? onExited = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();

        using var process = new Process { StartInfo = CreateStartInfo(request) };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start '{request.FileName}'.");
        }

        TryApplyPriority(process, request.PriorityClass);
        using var cancellationRegistration = cancellationToken.Register(() => process.TryKill());
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        var stdinTask = WriteStandardInputAsync(process, request.StandardInput, cancellationToken);

        try
        {
            var reader = process.StandardOutput;
            var buffer = new char[8192];
            var current = new StringBuilder();
            int read;

            while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
            {
                for (var i = 0; i < read; i++)
                {
                    var value = buffer[i];
                    if (value == separator)
                    {
                        yield return current.ToString();
                        current.Clear();
                    }
                    else
                    {
                        current.Append(value);
                    }
                }
            }

            if (current.Length > 0)
            {
                yield return current.ToString();
            }
        }
        finally
        {
            process.TryKill();
            try
            {
                await stdinTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        watch.Stop();

        onExited?.Invoke(new ProcessResult(string.Empty, stderr, process.ExitCode, watch.Elapsed));
    }

    private static ProcessStartInfo CreateStartInfo(ProcessRequest request)
    {
        var redirectStandardInput = request.StandardInput is not null;
        var psi = new ProcessStartInfo
        {
            FileName = request.FileName,
            WorkingDirectory = request.WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = redirectStandardInput,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = TextEncodings.Utf8NoBom,
            StandardErrorEncoding = TextEncodings.Utf8NoBom,
        };

        if (request.Environment is not null)
        {
            foreach (var pair in request.Environment)
            {
                psi.Environment[pair.Key] = pair.Value;
            }
        }

        if (redirectStandardInput)
        {
            psi.StandardInputEncoding = TextEncodings.Utf8NoBom;
        }

        foreach (var argument in request.Arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        return psi;
    }

    private static async Task WriteStandardInputAsync(Process process, string? input, CancellationToken cancellationToken)
    {
        if (input is null)
        {
            return;
        }

        try
        {
            await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The process exited before consuming all input; its exit code and stderr describe the failure.
        }
        finally
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
            }
        }
    }

    private static async Task<string> ReadWithOutputAsync(
        StreamReader reader,
        Action<string> onOutput,
        CancellationToken cancellationToken)
    {
        var buffer = new char[2048];
        var builder = new StringBuilder();
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
        {
            builder.Append(buffer, 0, read);
            onOutput(new string(buffer, 0, read));
        }

        return builder.ToString();
    }

    private static void TryApplyPriority(Process process, ProcessPriorityClass? priority)
    {
        if (priority is not { } value)
        {
            return;
        }

        try
        {
            process.PriorityClass = value;
        }
        catch (Exception exception) when (exception is InvalidOperationException or PlatformNotSupportedException or Win32Exception or NotSupportedException)
        {
        }
    }
}
