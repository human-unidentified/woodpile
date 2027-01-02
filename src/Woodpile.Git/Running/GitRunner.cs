using System.Diagnostics;
using System.Runtime.CompilerServices;
using Woodpile.Platform.Logging;
using Woodpile.Platform.Processes;

namespace Woodpile.Git.Running;

public sealed class GitRunner
{
    private readonly string _executablePath;
    private readonly ICommandLog? _log;
    private readonly AskPass? _askPass;
    private readonly ProcessRunner _processRunner = new();

    public GitRunner(string executablePath, ICommandLog? log = null, AskPass? askPass = null, GitVersion? version = null)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("Git executable path is required.", nameof(executablePath));
        }

        _executablePath = executablePath;
        _log = log;
        _askPass = askPass;
        Version = version;
    }

    public string ExecutablePath => _executablePath;

    public GitVersion? Version { get; }

    // For the window tests: git starts only after this task, so a test can change the window during a read.
    internal Task StartGate { get; set; } = Task.CompletedTask;

    // For the tests: a finished call returns only after this task. A command log that blocks instead holds the
    // calling thread when git ended before the first await, and that can be the UI thread.
    internal Func<IReadOnlyList<string>, Task>? EndGate { get; set; }

    // For the tests: replaces the time limits of the safety checks. On a busy machine a check stops at the real
    // limit and refuses the operation, or leaves files unchecked.
    internal TimeSpan? CheckLimit { get; init; }

    /// <summary>"cat-file --batch-command" failed: this git is older than 2.36.</summary>
    internal bool LacksBatchCommand { get; set; }

    public async Task<GitResult> RunAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        GitOptions? options = null,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        await StartGate.ConfigureAwait(false);
        options ??= GitOptions.Default;
        var fullArguments = BuildArguments(arguments);
        var request = CreateRequest(repoPath, fullArguments, options);
        var watch = Stopwatch.StartNew();
        onOutput?.Invoke(CommandLogText.ProgressCommandLine(fullArguments));

        ProcessResult result;
        try
        {
            result = await _processRunner.RunAsync(request, onOutput, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            LogCancelled(repoPath, fullArguments, watch.Elapsed);
            throw;
        }
        catch (Exception exception)
        {
            LogStopped(repoPath, fullArguments, watch.Elapsed, exception.Message);
            throw;
        }

        if (result.ExitCode != 0)
        {
            onOutput?.Invoke(CommandLogText.ProgressExitLine(result.ExitCode));
        }

        Complete(repoPath, fullArguments, result, options, options.ThrowOnError);
        await WaitAtEndGateAsync(fullArguments).ConfigureAwait(false);

        return new GitResult(result.StandardOutput, result.StandardError, result.ExitCode);
    }

    /// <summary>Writes the raw stdout bytes of a git command to <paramref name="destination"/>. The result has an empty output.</summary>
    public async Task<GitResult> RunToStreamAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        Stream destination,
        GitOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        await StartGate.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        options ??= GitOptions.Default;
        var fullArguments = BuildArguments(arguments);
        var request = CreateRequest(repoPath, fullArguments, options);
        var watch = Stopwatch.StartNew();

        ProcessResult result;
        try
        {
            result = await _processRunner.RunToStreamAsync(request, destination, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            LogCancelled(repoPath, fullArguments, watch.Elapsed);
            throw;
        }
        catch (Exception exception)
        {
            LogStopped(repoPath, fullArguments, watch.Elapsed, exception.Message);
            throw;
        }

        Complete(repoPath, fullArguments, result, options, options.ThrowOnError);

        return new GitResult(string.Empty, result.StandardError, result.ExitCode);
    }

    /// <summary>A background read of a patch. The git process is killed when a limit of the budget is reached.</summary>
    internal async Task<PatchRead> ReadPatchAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        PatchReadBudget budget,
        int? normalExitCode = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(budget);
        cancellationToken.ThrowIfCancellationRequested();
        await StartGate.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfPatchBudgetTerminal(budget);

        var options = new GitOptions { BackgroundRead = true, KillOnCancel = true, ThrowOnError = true };
        var fullArguments = BuildArguments(arguments);
        var request = CreateRequest(repoPath, fullArguments, options);
        using var destination = new PatchReadStream(budget);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.TimeoutToken);
        var watch = Stopwatch.StartNew();

        ProcessResult result;
        try
        {
            result = await _processRunner.RunToStreamAsync(
                request,
                destination,
                MaxPatchStandardErrorBytes,
                linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                LogCancelled(repoPath, fullArguments, watch.Elapsed);
                throw;
            }

            if (budget.IsTimedOut)
            {
                LogStopped(repoPath, fullArguments, watch.Elapsed, PatchTimeoutError);
                throw new PatchReadTimedOutException();
            }

            LogStopped(repoPath, fullArguments, watch.Elapsed, exception.Message);
            throw;
        }
        catch (PatchReadLimitException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                LogCancelled(repoPath, fullArguments, watch.Elapsed);
                throw new OperationCanceledException(cancellationToken);
            }

            if (destination.IsFileTooLarge)
            {
                LogStopped(repoPath, fullArguments, watch.Elapsed, PatchFileLimitError);
                return new PatchRead(destination.ToArray(), EndsInLargeFile: true);
            }

            LogStopped(repoPath, fullArguments, watch.Elapsed, PatchLimitError);
            throw;
        }
        catch (PatchReadTimedOutException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                LogCancelled(repoPath, fullArguments, watch.Elapsed);
                throw new OperationCanceledException(cancellationToken);
            }

            LogStopped(repoPath, fullArguments, watch.Elapsed, PatchTimeoutError);
            throw;
        }
        catch (Exception exception)
        {
            LogStopped(repoPath, fullArguments, watch.Elapsed, exception.Message);
            throw;
        }

        CompletePatch(repoPath, fullArguments, result, normalExitCode);
        await WaitAtEndGateAsync(fullArguments).ConfigureAwait(false);
        return new PatchRead(destination.ToArray(), EndsInLargeFile: false);
    }

    /// <summary>A command that <paramref name="talk"/> feeds through its input while it reads the answers.</summary>
    internal async Task RunDialogAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        Func<Stream, Stream, CancellationToken, Task> talk,
        GitOptions options,
        CancellationToken cancellationToken)
    {
        var fullArguments = BuildArguments(arguments);
        var request = CreateRequest(repoPath, fullArguments, options);
        var watch = Stopwatch.StartNew();

        ProcessResult result;
        try
        {
            result = await _processRunner.RunDialogAsync(request, talk, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            LogCancelled(repoPath, fullArguments, watch.Elapsed);
            throw;
        }

        Complete(repoPath, fullArguments, result, options, throwOnError: true);
    }

    public async IAsyncEnumerable<string> StreamAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        char separator,
        GitOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await StartGate.ConfigureAwait(false);
        options ??= GitOptions.Default;
        var fullArguments = BuildArguments(arguments);
        var request = CreateRequest(repoPath, fullArguments, options);

        await foreach (var item in _processRunner.StreamAsync(
            request,
            separator,
            result => Complete(repoPath, fullArguments, result, options, options.ThrowOnError),
            elapsed => LogCancelled(repoPath, fullArguments, elapsed),
            cancellationToken).ConfigureAwait(false))
        {
            yield return item;
        }
    }

    private Task WaitAtEndGateAsync(IReadOnlyList<string> arguments) => EndGate?.Invoke(arguments) ?? Task.CompletedTask;

    private void Complete(
        string repoPath,
        IReadOnlyList<string> arguments,
        ProcessResult result,
        GitOptions options,
        bool throwOnError)
    {
        _log?.Log(new CommandLogEntry(
            _executablePath,
            arguments,
            repoPath,
            result.Duration,
            result.ExitCode,
            result.ExitCode == 0 ? null : result.StandardError)
        {
            IsNormalExit = result.ExitCode == options.NormalExitCode,
        });

        if (result.ExitCode != 0 && throwOnError)
        {
            throw new GitException(_executablePath, arguments, repoPath, result.ExitCode, result.StandardError);
        }
    }

    private void CompletePatch(
        string repoPath,
        IReadOnlyList<string> arguments,
        ProcessResult result,
        int? normalExitCode)
    {
        var stderr = result.StandardErrorTruncated
            ? result.StandardError + (result.StandardError.Length > 0 ? "\n" : string.Empty) + "[stderr truncated]"
            : result.StandardError;
        _log?.Log(new CommandLogEntry(
            _executablePath,
            arguments,
            repoPath,
            result.Duration,
            result.ExitCode,
            result.ExitCode == 0 ? null : stderr)
        {
            IsNormalExit = result.ExitCode == normalExitCode,
        });

        if (result.ExitCode != 0 && result.ExitCode != normalExitCode)
        {
            throw new GitException(_executablePath, arguments, repoPath, result.ExitCode, result.StandardError)
            {
                StandardErrorTruncated = result.StandardErrorTruncated,
            };
        }
    }

    private void LogStopped(string repoPath, IReadOnlyList<string> arguments, TimeSpan elapsed, string error) =>
        _log?.Log(new CommandLogEntry(_executablePath, arguments, repoPath, elapsed, null, error));

    private static void ThrowIfPatchBudgetTerminal(PatchReadBudget budget)
    {
        if (budget.IsTimedOut)
        {
            throw new PatchReadTimedOutException();
        }

        if (budget.IsExhausted)
        {
            throw new PatchReadLimitException();
        }
    }

    private const int MaxPatchStandardErrorBytes = 256 * 1024;
    private const string PatchLimitError = "Diff input limit exceeded";
    private const string PatchTimeoutError = "Diff timed out";
    private const string PatchFileLimitError = "Stopped: the diff of one file is over the size limit";

    private void LogCancelled(string repoPath, IReadOnlyList<string> arguments, TimeSpan elapsed) =>
        _log?.Log(new CommandLogEntry(_executablePath, arguments, repoPath, elapsed, null, "Cancelled") { IsNormalExit = true });

    internal static readonly string[] DefaultConfig = ["core.quotepath=false", "color.ui=false"];

    private static List<string> BuildArguments(IReadOnlyList<string> arguments)
    {
        var result = new List<string>(arguments.Count + (DefaultConfig.Length * 2));
        foreach (var setting in DefaultConfig)
        {
            result.Add("-c");
            result.Add(setting);
        }

        result.AddRange(arguments);
        return result;
    }

    private ProcessRequest CreateRequest(string repoPath, IReadOnlyList<string> arguments, GitOptions options)
    {
        var environment = new Dictionary<string, string>
        {
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GIT_LITERAL_PATHSPECS"] = "1",
            // It wins over "--unified". An empty value does nothing.
            ["GIT_DIFF_OPTS"] = string.Empty,
            ["LC_ALL"] = "C",
        };
        if (options.BackgroundRead)
        {
            environment["GIT_OPTIONAL_LOCKS"] = "0";
        }

        if (options.AdditionalEnvironment is not null)
        {
            foreach (var pair in options.AdditionalEnvironment)
            {
                environment[pair.Key] = pair.Value;
            }
        }

        _askPass?.AddTo(environment, deny: options.BackgroundRead);

        return new ProcessRequest(_executablePath, arguments, repoPath)
        {
            Environment = environment,
            StandardInput = options.StandardInput,
            PriorityClass = options.PriorityClass,
            KillOnCancel = options.KillOnCancel ?? options.BackgroundRead,
        };
    }
}
