using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class StashOps
{
    private readonly GitRunner _runner;

    public StashOps(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<IReadOnlyList<StashEntry>> ListAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["stash", "list", "-z", "--format=%gd%x1f%gs%x1f%at%x1f%H"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return StashParser.ParseList(result.StandardOutput);
    }

    public async Task CreateAsync(
        string repoPath,
        string? message = null,
        bool includeUntracked = false,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "stash", "push" };
        if (includeUntracked)
        {
            arguments.Add("-u");
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            arguments.Add("-m");
            arguments.Add(message.Trim());
        }

        await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions
            {
                // git stash internally matches pathspecs, so literal pathspecs break -u.
                AdditionalEnvironment = new Dictionary<string, string> { ["GIT_LITERAL_PATHSPECS"] = "0" },
            },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DiffFile>> ReadDiffAsync(
        string repoPath,
        string stashRef,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["stash", "show", "-p", ..DiffArgs.Patch, "--include-untracked", stashRef],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return DiffParser.Parse(result.StandardOutput);
    }

    public async Task<GitResult> ApplyAsync(
        string repoPath,
        string stashRef,
        Action<string>? onOutput = null,
        string? expectedSha = null,
        CancellationToken cancellationToken = default)
    {
        await VerifyStashAsync(repoPath, stashRef, expectedSha, cancellationToken).ConfigureAwait(false);
        return await RunApplyCommandAsync(repoPath, ["stash", "apply", stashRef], onOutput, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GitResult> PopAsync(
        string repoPath,
        string stashRef,
        Action<string>? onOutput = null,
        string? expectedSha = null,
        CancellationToken cancellationToken = default)
    {
        await VerifyStashAsync(repoPath, stashRef, expectedSha, cancellationToken).ConfigureAwait(false);
        return await RunApplyCommandAsync(repoPath, ["stash", "pop", stashRef], onOutput, cancellationToken).ConfigureAwait(false);
    }

    public async Task DropAsync(
        string repoPath,
        string stashRef,
        Action<string>? onOutput = null,
        string? expectedSha = null,
        CancellationToken cancellationToken = default)
    {
        await VerifyStashAsync(repoPath, stashRef, expectedSha, cancellationToken).ConfigureAwait(false);
        await _runner.RunAsync(
            repoPath,
            ["stash", "drop", stashRef],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    private async Task VerifyStashAsync(
        string repoPath,
        string stashRef,
        string? expectedSha,
        CancellationToken cancellationToken)
    {
        if (expectedSha is null)
        {
            return;
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", stashRef],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var actualSha = result.StandardOutput.Trim();
        if (result.ExitCode != 0 || !string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Stash list changed. Refresh and try again.");
        }
    }

    private async Task<GitResult> RunApplyCommandAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        Action<string>? onOutput,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { ThrowOnError = false },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            return result;
        }

        var output = result.StandardOutput + "\n" + result.StandardError;
        if (result.ExitCode == 1 && output.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase))
        {
            return result;
        }

        throw new GitException(_runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
    }
}
