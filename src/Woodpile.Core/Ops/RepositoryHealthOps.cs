using System.Diagnostics;
using Woodpile.Core.Git;
using Woodpile.Core.Model;

namespace Woodpile.Core.Ops;

public sealed class RepositoryHealthOps
{
    private readonly GitRunner _runner;

    public RepositoryHealthOps(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<RepositoryHealth> ReadAsync(
        string repoPath,
        string commonDir,
        CancellationToken cancellationToken = default)
    {
        var fsmonitor = await ReadConfigValueAsync(repoPath, "core.fsmonitor", cancellationToken).ConfigureAwait(false);
        var untrackedCache = await ReadConfigValueAsync(repoPath, "core.untrackedCache", cancellationToken).ConfigureAwait(false);
        return new RepositoryHealth(
            IsEnabledValue(fsmonitor),
            IsEnabledValue(untrackedCache),
            HasCommitGraph(commonDir));
    }

    public async Task<RepositoryHealthOptimizationResult> OptimizeAsync(
        string repoPath,
        string commonDir,
        bool allowFsmonitor,
        long statusBeforeMs,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        onOutput?.Invoke("Enabling untracked cache...\n");
        await _runner.RunAsync(
            repoPath,
            ["config", "core.untrackedCache", "true"],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);

        var health = await ReadAsync(repoPath, commonDir, cancellationToken).ConfigureAwait(false);
        if (!health.HasCommitGraph)
        {
            onOutput?.Invoke("Writing commit-graph...\n");
            await _runner.RunAsync(
                repoPath,
                ["commit-graph", "write", "--reachable", "--changed-paths"],
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
        }

        await _runner.RunAsync(
            repoPath,
            ["config", "fetch.writeCommitGraph", "true"],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);

        health = await ReadAsync(repoPath, commonDir, cancellationToken).ConfigureAwait(false);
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
                ["config", "core.fsmonitor", "true"],
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
            try
            {
                fsmonitorAfterMs = await MeasureStatusAsync(repoPath, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await RestoreLocalConfigValueAsync(repoPath, "core.fsmonitor", hadLocalValue, localValue)
                    .ConfigureAwait(false);
                throw;
            }

            if (fsmonitorAfterMs > fsmonitorBeforeMs)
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

        health = await ReadAsync(repoPath, commonDir, cancellationToken).ConfigureAwait(false);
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
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken).ConfigureAwait(false);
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
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken).ConfigureAwait(false);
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
            new GitOptions { ThrowOnError = false },
            CancellationToken.None).ConfigureAwait(false);
    }

    private async Task<long> MeasureStatusAsync(string repoPath, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        await _runner.RunAsync(
            repoPath,
            ["status", "--porcelain=v2", "-z", "--branch"],
            new GitOptions { BackgroundRead = true },
            cancellationToken).ConfigureAwait(false);
        watch.Stop();
        return watch.ElapsedMilliseconds;
    }

    private static bool HasCommitGraph(string commonDir)
    {
        var infoDir = Path.Combine(commonDir, "objects", "info");
        return File.Exists(Path.Combine(infoDir, "commit-graph"))
            || Directory.Exists(Path.Combine(infoDir, "commit-graphs"));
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
