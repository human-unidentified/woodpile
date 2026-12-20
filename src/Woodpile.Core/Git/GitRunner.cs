using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace Woodpile.Core.Git;

public sealed class GitRunner
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly string _executablePath;
    private readonly IGitLog? _log;

    public GitRunner(string executablePath, IGitLog? log = null)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("Git executable path is required.", nameof(executablePath));
        }

        _executablePath = executablePath;
        _log = log;
    }

    public string ExecutablePath => _executablePath;

    public async Task<GitResult> RunAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        GitOptions? options = null,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        options ??= GitOptions.Default;
        var fullArguments = BuildArguments(arguments);
        var psi = CreateStartInfo(repoPath, fullArguments, options, redirectStandardInput: options.StandardInput is not null);

        using var process = new Process { StartInfo = psi };
        var watch = Stopwatch.StartNew();

        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start git at '{_executablePath}'.");
        }

        TryApplyPriority(process, options);
        using var cancellationRegistration = cancellationToken.Register(() => TryKill(process));

        try
        {
            var stdoutTask = onOutput is null
                ? process.StandardOutput.ReadToEndAsync(cancellationToken)
                : ReadWithOutputAsync(process.StandardOutput, onOutput, cancellationToken);
            var stderrTask = onOutput is null
                ? process.StandardError.ReadToEndAsync(cancellationToken)
                : ReadWithOutputAsync(process.StandardError, onOutput, cancellationToken);

            if (options.StandardInput is not null)
            {
                try
                {
                    await process.StandardInput.WriteAsync(options.StandardInput.AsMemory(), cancellationToken).ConfigureAwait(false);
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

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            watch.Stop();

            _log?.Log(new GitLogEntry(
                _executablePath,
                fullArguments,
                repoPath,
                watch.Elapsed,
                process.ExitCode,
                process.ExitCode == 0 ? null : stderr));

            if (process.ExitCode != 0 && options.ThrowOnError)
            {
                throw new GitException(_executablePath, fullArguments, repoPath, process.ExitCode, stderr);
            }

            return new GitResult(stdout, stderr, process.ExitCode);
        }
        catch (OperationCanceledException)
        {
            watch.Stop();
            _log?.Log(new GitLogEntry(_executablePath, fullArguments, repoPath, watch.Elapsed, null, "Cancelled"));
            throw;
        }
    }

    public async IAsyncEnumerable<string> StreamAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        char separator,
        GitOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        options ??= GitOptions.Default;
        var fullArguments = BuildArguments(arguments);
        var psi = CreateStartInfo(repoPath, fullArguments, options, redirectStandardInput: options.StandardInput is not null);
        var watch = Stopwatch.StartNew();

        using var process = new Process { StartInfo = psi };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start git at '{_executablePath}'.");
        }

        TryApplyPriority(process, options);
        using var cancellationRegistration = cancellationToken.Register(() => TryKill(process));
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        var stdinTask = WriteStandardInputAsync(process, options.StandardInput, cancellationToken);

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
            if (!process.HasExited)
            {
                TryKill(process);
            }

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

        _log?.Log(new GitLogEntry(
            _executablePath,
            fullArguments,
            repoPath,
            watch.Elapsed,
            process.ExitCode,
            process.ExitCode == 0 ? null : stderr));

        if (process.ExitCode != 0 && options.ThrowOnError)
        {
            throw new GitException(_executablePath, fullArguments, repoPath, process.ExitCode, stderr);
        }
    }

    private static List<string> BuildArguments(IReadOnlyList<string> arguments)
    {
        var result = new List<string>(arguments.Count + 4)
        {
            "-c",
            "core.quotepath=false",
            "-c",
            "color.ui=false",
        };

        result.AddRange(arguments);
        return result;
    }

    private ProcessStartInfo CreateStartInfo(
        string repoPath,
        IReadOnlyList<string> arguments,
        GitOptions options,
        bool redirectStandardInput)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _executablePath,
            WorkingDirectory = repoPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = redirectStandardInput,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom,
        };

        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_LITERAL_PATHSPECS"] = "1";
        psi.Environment["LC_ALL"] = "C";
        if (options.BackgroundRead)
        {
            psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        }

        if (options.AdditionalEnvironment is not null)
        {
            foreach (var pair in options.AdditionalEnvironment)
            {
                psi.Environment[pair.Key] = pair.Value;
            }
        }

        if (redirectStandardInput && options.StandardInput is not null)
        {
            psi.StandardInputEncoding = Utf8NoBom;
        }

        foreach (var argument in arguments)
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

    private static void TryApplyPriority(Process process, GitOptions options)
    {
        if (options.PriorityClass is not { } priority)
        {
            return;
        }

        try
        {
            process.PriorityClass = priority;
        }
        catch (Exception exception) when (exception is InvalidOperationException or PlatformNotSupportedException or Win32Exception or NotSupportedException)
        {
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
    }
}
