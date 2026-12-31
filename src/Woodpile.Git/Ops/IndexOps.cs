using System.Text;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class IndexOps
{
    // With "submodule.recurse", a restore also throws away the work inside a submodule.
    private static readonly string[] NoSubmoduleRecurse = ["-c", "submodule.recurse=false"];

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

        await _runner.RunAsync(
            repoPath,
            ["add", "--pathspec-from-file=-", "--pathspec-file-nul"],
            new GitOptions { StandardInput = BuildPathspecInput(paths) },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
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

        var input = BuildPathspecInput(paths);
        if (!await HasHeadAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            await _runner.RunAsync(
                repoPath,
                ["rm", "--cached", "-r", "--pathspec-from-file=-", "--pathspec-file-nul"],
                new GitOptions { StandardInput = input },
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
            return;
        }

        await _runner.RunAsync(
            repoPath,
            ["restore", "--staged", "--pathspec-from-file=-", "--pathspec-file-nul"],
            new GitOptions { StandardInput = input },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    // Only a repository without commits needs "rm --cached". With a HEAD, a failed restore must not empty the index.
    private async Task<bool> HasHeadAsync(string repoPath, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "-q", "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    public async Task UnstageAllAsync(
        string repoPath,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = await HasHeadAsync(repoPath, cancellationToken).ConfigureAwait(false)
            ? new[] { "restore", "--staged", "." }
            : new[] { "rm", "-r", "--cached", "." };
        await _runner.RunAsync(
            repoPath,
            arguments,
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

        await _runner.RunAsync(
            repoPath,
            [.. NoSubmoduleRecurse, "restore", "--worktree", "--pathspec-from-file=-", "--pathspec-file-nul"],
            new GitOptions { StandardInput = BuildPathspecInput(paths) },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task RestoreIndexAndWorktreeAsync(
        string repoPath,
        IReadOnlyList<string> paths,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (paths.Count == 0)
        {
            return;
        }

        await _runner.RunAsync(
            repoPath,
            [.. NoSubmoduleRecurse, "restore", "--staged", "--worktree", "--pathspec-from-file=-", "--pathspec-file-nul"],
            new GitOptions { StandardInput = BuildPathspecInput(paths) },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    private static string BuildPathspecInput(IReadOnlyList<string> paths)
    {
        var builder = new StringBuilder();
        foreach (var path in paths)
        {
            builder.Append(path).Append('\0');
        }

        return builder.ToString();
    }
}
