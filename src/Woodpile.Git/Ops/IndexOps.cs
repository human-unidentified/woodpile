using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class IndexOps
{
    private readonly GitRunner _runner;

    public IndexOps(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task StageAsync(
        string repoPath,
        IReadOnlyList<string> paths,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (paths.Count == 0)
        {
            return;
        }

        var arguments = new List<string> { "add", "--" };
        arguments.AddRange(paths);
        await _runner.RunAsync(repoPath, arguments, cancellationToken: cancellationToken, onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task StageAllAsync(
        string repoPath,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        await _runner.RunAsync(
            repoPath,
            ["add", "-A"],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task UnstageAsync(
        string repoPath,
        IReadOnlyList<string> paths,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (paths.Count == 0)
        {
            return;
        }

        var arguments = new List<string> { "restore", "--staged", "--" };
        arguments.AddRange(paths);
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { ThrowOnError = false },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            return;
        }

        var fallback = new List<string> { "rm", "--cached", "-r", "--" };
        fallback.AddRange(paths);
        await _runner.RunAsync(repoPath, fallback, cancellationToken: cancellationToken, onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task UnstageAllAsync(
        string repoPath,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["restore", "--staged", "."],
            new GitOptions { ThrowOnError = false },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            return;
        }

        await _runner.RunAsync(
            repoPath,
            ["rm", "-r", "--cached", "."],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task ApplyPatchToIndexAsync(
        string repoPath,
        string patch,
        bool reverse = false,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "apply", "--cached", "--whitespace=nowarn" };
        if (reverse)
        {
            arguments.Add("--reverse");
        }

        arguments.Add("-");
        await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { StandardInput = patch },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task ApplyPatchToWorktreeAsync(
        string repoPath,
        string patch,
        bool reverse = true,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "apply", "--whitespace=nowarn" };
        if (reverse)
        {
            arguments.Add("--reverse");
        }

        arguments.Add("-");
        await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { StandardInput = patch },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task RestoreWorktreeAsync(
        string repoPath,
        IReadOnlyList<string> paths,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (paths.Count == 0)
        {
            return;
        }

        var arguments = new List<string> { "restore", "--worktree", "--" };
        arguments.AddRange(paths);
        await _runner.RunAsync(repoPath, arguments, cancellationToken: cancellationToken, onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task RestoreAllWorktreeAsync(
        string repoPath,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        await _runner.RunAsync(
            repoPath,
            ["restore", "--staged", "--worktree", "--", "."],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }
}
