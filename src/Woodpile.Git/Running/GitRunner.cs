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

    public GitRunner(string executablePath, ICommandLog? log = null, AskPass? askPass = null)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("Git executable path is required.", nameof(executablePath));
        }

        _executablePath = executablePath;
        _log = log;
        _askPass = askPass;
    }

    public string ExecutablePath => _executablePath;

    // For the window tests: git starts only after this task, so a test can change the window during a read.
    internal Task StartGate { get; set; } = Task.CompletedTask;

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
            watch.Stop();
            _log?.Log(new CommandLogEntry(_executablePath, fullArguments, repoPath, watch.Elapsed, null, "Cancelled"));
            throw;
        }

        _log?.Log(new CommandLogEntry(
            _executablePath,
            fullArguments,
            repoPath,
            result.Duration,
            result.ExitCode,
            result.ExitCode == 0 ? null : result.StandardError)
        {
            IsNormalExit = result.ExitCode == options.NormalExitCode,
        });

        if (result.ExitCode != 0)
        {
            onOutput?.Invoke(CommandLogText.ProgressExitLine(result.ExitCode));
        }

        if (result.ExitCode != 0 && options.ThrowOnError)
        {
            throw new GitException(_executablePath, fullArguments, repoPath, result.ExitCode, result.StandardError);
        }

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
            watch.Stop();
            _log?.Log(new CommandLogEntry(_executablePath, fullArguments, repoPath, watch.Elapsed, null, "Cancelled"));
            throw;
        }

        _log?.Log(new CommandLogEntry(
            _executablePath,
            fullArguments,
            repoPath,
            result.Duration,
            result.ExitCode,
            result.ExitCode == 0 ? null : result.StandardError));

        if (result.ExitCode != 0 && options.ThrowOnError)
        {
            throw new GitException(_executablePath, fullArguments, repoPath, result.ExitCode, result.StandardError);
        }

        return new GitResult(string.Empty, result.StandardError, result.ExitCode);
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
            watch.Stop();
            _log?.Log(new CommandLogEntry(_executablePath, fullArguments, repoPath, watch.Elapsed, null, "Cancelled"));
            throw;
        }

        _log?.Log(new CommandLogEntry(
            _executablePath,
            fullArguments,
            repoPath,
            result.Duration,
            result.ExitCode,
            result.ExitCode == 0 ? null : result.StandardError));

        if (result.ExitCode != 0)
        {
            throw new GitException(_executablePath, fullArguments, repoPath, result.ExitCode, result.StandardError);
        }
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

        void OnExited(ProcessResult result)
        {
            _log?.Log(new CommandLogEntry(
                _executablePath,
                fullArguments,
                repoPath,
                result.Duration,
                result.ExitCode,
                result.ExitCode == 0 ? null : result.StandardError));

            if (result.ExitCode != 0 && options.ThrowOnError)
            {
                throw new GitException(_executablePath, fullArguments, repoPath, result.ExitCode, result.StandardError);
            }
        }

        await foreach (var item in _processRunner.StreamAsync(request, separator, OnExited, cancellationToken).ConfigureAwait(false))
        {
            yield return item;
        }
    }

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
