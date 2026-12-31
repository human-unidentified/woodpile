using System.Diagnostics;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class RepositoryHealthOps
{
    private static readonly string[] EnableUntrackedCache = ["config", "core.untrackedCache", "true"];
    private static readonly string[] WriteCommitGraph = ["commit-graph", "write", "--reachable", "--changed-paths"];
    private static readonly string[] WriteCommitGraphOnFetch = ["config", "fetch.writeCommitGraph", "true"];
    private static readonly string[] EnableFsmonitor = ["config", "core.fsmonitor", "true"];

    private readonly GitRunner _runner;

    public RepositoryHealthOps(GitRunner runner)
    {
        _runner = runner;
    }

    public static bool ShouldKeepFsmonitor(long statusBeforeMs, long statusAfterMs) =>
        statusAfterMs <= statusBeforeMs;

    /// <summary>The commands that <see cref="OptimizeAsync"/> runs to change a repository in this state.</summary>
    public static IReadOnlyList<string> PlannedCommands(RepositoryHealth health, bool allowFsmonitor)
    {
        var commands = new List<string[]> { EnableUntrackedCache };
        if (!health.HasChangedPathFilters)
        {
            commands.Add(WriteCommitGraph);
        }

        commands.Add(WriteCommitGraphOnFetch);
        if (allowFsmonitor && !health.FsmonitorEnabled)
        {
            commands.Add(EnableFsmonitor);
        }

        return commands.Select(arguments => $"git {string.Join(' ', arguments)}").ToList();
    }

    public async Task<RepositoryHealth> ReadAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var fsmonitor = await ReadConfigValueAsync(repoPath, "core.fsmonitor", cancellationToken).ConfigureAwait(false);
        var untrackedCache = await ReadConfigValueAsync(repoPath, "core.untrackedCache", cancellationToken).ConfigureAwait(false);
        var hasChangedPathFiltersKnown = CommitGraph.TryHasChangedPathFilters(
            repoPath,
            cancellationToken,
            out var hasChangedPathFilters);
        return new RepositoryHealth(
            IsEnabledValue(fsmonitor),
            IsEnabledValue(untrackedCache),
            CommitGraph.Exists(repoPath),
            hasChangedPathFilters,
            hasChangedPathFiltersKnown);
    }

    public async Task<RepositoryHealthOptimizationResult> OptimizeAsync(
        string repoPath,
        bool allowFsmonitor,
        long statusBeforeMs,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        onOutput?.Invoke("Enabling untracked cache...\n");
        await _runner.RunAsync(
            repoPath,
            EnableUntrackedCache,
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);

        var health = await ReadAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (!health.HasChangedPathFilters)
        {
            onOutput?.Invoke("Writing commit-graph...\n");
            await _runner.RunAsync(
                repoPath,
                WriteCommitGraph,
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
        }

        await _runner.RunAsync(
            repoPath,
            WriteCommitGraphOnFetch,
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);

        health = await ReadAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var fsmonitorReverted = false;
        long fsmonitorBeforeMs = 0;
        long fsmonitorAfterMs = 0;
        if (allowFsmonitor && !health.FsmonitorEnabled)
        {
            var (hadLocalValue, localValue) = await ReadLocalConfigValueAsync(
                repoPath,
                "core.fsmonitor",
                cancellationToken).ConfigureAwait(false);
            fsmonitorBeforeMs = await MeasureStatusAsync(repoPath, cancellationToken).ConfigureAwait(false);
            onOutput?.Invoke($"Enabling fsmonitor (status before: {fsmonitorBeforeMs} ms)...\n");
            await _runner.RunAsync(
                repoPath,
                EnableFsmonitor,
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
            try
            {
                // The first status starts the monitor and fills its cache, so its time says nothing about later runs.
                await MeasureStatusAsync(repoPath, cancellationToken).ConfigureAwait(false);
                fsmonitorAfterMs = await MeasureStatusAsync(repoPath, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await RestoreLocalConfigValueAsync(repoPath, "core.fsmonitor", hadLocalValue, localValue)
                    .ConfigureAwait(false);
                throw;
            }

            if (!ShouldKeepFsmonitor(fsmonitorBeforeMs, fsmonitorAfterMs))
            {
                await RestoreLocalConfigValueAsync(repoPath, "core.fsmonitor", hadLocalValue, localValue)
                    .ConfigureAwait(false);
                fsmonitorReverted = true;
                onOutput?.Invoke(
                    $"fsmonitor slowed status from {fsmonitorBeforeMs} ms to {fsmonitorAfterMs} ms; restored the previous setting.\n");
            }
            else
            {
                onOutput?.Invoke($"fsmonitor status after: {fsmonitorAfterMs} ms.\n");
            }
        }

        health = await ReadAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var statusAfterMs = await MeasureStatusAsync(repoPath, cancellationToken).ConfigureAwait(false);
        return new RepositoryHealthOptimizationResult(
            health,
            statusBeforeMs,
            statusAfterMs,
            fsmonitorReverted,
            fsmonitorBeforeMs,
            fsmonitorAfterMs);
    }

    private async Task<string?> ReadConfigValueAsync(
        string repoPath,
        string key,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["config", "--get", key],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    private async Task<(bool HasValue, string Value)> ReadLocalConfigValueAsync(
        string repoPath,
        string key,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["config", "--local", "--get", key],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            ? (true, result.StandardOutput.Trim())
            : (false, string.Empty);
    }

    private async Task RestoreLocalConfigValueAsync(
        string repoPath,
        string key,
        bool hadValue,
        string value)
    {
        if (hadValue)
        {
            await _runner.RunAsync(
                repoPath,
                ["config", "--local", "--replace-all", key, value],
                cancellationToken: CancellationToken.None).ConfigureAwait(false);
            return;
        }

        await _runner.RunAsync(
            repoPath,
            ["config", "--local", "--unset-all", key],
            new GitOptions { ThrowOnError = false, NormalExitCode = 5 },
            cancellationToken: CancellationToken.None).ConfigureAwait(false);
    }

    private async Task<long> MeasureStatusAsync(string repoPath, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        await _runner.RunAsync(
            repoPath,
            ["status", "--porcelain=v2", "-z", "--branch"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        watch.Stop();
        return watch.ElapsedMilliseconds;
    }

    private static bool IsEnabledValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "false" or "no" or "off" or "0" => false,
            _ => true,
        };
    }
}
