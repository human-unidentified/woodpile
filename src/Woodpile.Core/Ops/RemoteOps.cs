using Woodpile.Core.Git;

namespace Woodpile.Core.Ops;

public sealed class RemoteOps
{
    private readonly GitRunner _runner;

    public RemoteOps(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<string?> ReadRemoteUrlAsync(
        string repoPath,
        string? remoteName = null,
        CancellationToken cancellationToken = default)
    {
        var name = remoteName;
        if (string.IsNullOrWhiteSpace(name))
        {
            var remotes = await _runner.RunAsync(
                repoPath,
                ["remote"],
                new GitOptions { BackgroundRead = true },
                cancellationToken).ConfigureAwait(false);

            name = remotes.StandardOutput
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .FirstOrDefault();

            if (string.IsNullOrEmpty(name))
            {
                return null;
            }
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["remote", "get-url", name],
            new GitOptions { BackgroundRead = true },
            cancellationToken).ConfigureAwait(false);

        return result.StandardOutput.Trim();
    }

    public async Task FetchWithOptionsAsync(
        string repoPath,
        FetchOptions options,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        var arguments = new List<string> { "fetch" };
        if (options.AllRemotes)
        {
            arguments.Add("--all");
        }
        else if (!string.IsNullOrWhiteSpace(options.RemoteName))
        {
            arguments.Add(options.RemoteName);
        }

        if (options.Prune)
        {
            arguments.Add("--prune");
        }

        if (options.Tags)
        {
            arguments.Add("--tags");
        }

        if (options.ForceTags)
        {
            arguments.Add("--force");
        }

        arguments.Add("--progress");
        await _runner.RunAsync(
            repoPath,
            arguments,
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task<GitResult> PullWithOptionsAsync(
        string repoPath,
        PullOptions options,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        var arguments = new List<string> { "pull" };
        if (options.Rebase)
        {
            arguments.Add("--rebase");
        }
        else if (options.FastForwardOnly)
        {
            arguments.Add("--ff-only");
        }
        else
        {
            if (!options.CommitMerged)
            {
                arguments.Add("--no-commit");
            }

            if (options.IncludeMessages)
            {
                arguments.Add("--log");
            }

            if (options.NoFastForward)
            {
                arguments.Add("--no-ff");
            }
        }

        arguments.Add("--progress");
        arguments.Add(options.Remote);
        arguments.Add(options.RemoteBranch);

        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { ThrowOnError = false },
            cancellationToken,
            onOutput).ConfigureAwait(false);

        if (result.ExitCode != 0 && result.ExitCode != 1)
        {
            throw new GitException(_runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
        }

        return result;
    }

    public async Task PushWithOptionsAsync(
        string repoPath,
        PushOptions options,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        var arguments = new List<string> { "push", "--progress" };
        if (options.ForcePush)
        {
            arguments.Add("--force-with-lease");
        }

        if (options.PushAllTags)
        {
            arguments.Add("--tags");
        }

        if (options.Track)
        {
            arguments.Add("-u");
        }

        arguments.Add(options.Remote);
        arguments.Add($"{options.LocalBranch}:{options.RemoteBranch}");
        await _runner.RunAsync(
            repoPath,
            arguments,
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> ListRemoteHeadsAsync(
        string repoPath,
        string remote,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["ls-remote", "--heads", remote],
            new GitOptions { BackgroundRead = true },
            cancellationToken).ConfigureAwait(false);

        var heads = new List<string>();
        foreach (var rawLine in result.StandardOutput.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var tab = line.IndexOf('\t');
            if (tab < 0)
            {
                continue;
            }

            var reference = line[(tab + 1)..];
            const string prefix = "refs/heads/";
            if (reference.StartsWith(prefix, StringComparison.Ordinal))
            {
                heads.Add(reference[prefix.Length..]);
            }
        }

        heads.Sort(StringComparer.Ordinal);
        return heads;
    }

    public async Task FetchAsync(string repoPath, CancellationToken cancellationToken = default, Action<string>? onOutput = null)
    {
        await _runner.RunAsync(
            repoPath,
            ["fetch", "--all", "--prune", "--progress"],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task PullAsync(
        string repoPath,
        PullStrategy strategy,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        var arguments = strategy switch
        {
            PullStrategy.Merge => new[] { "pull", "--no-rebase", "--progress" },
            PullStrategy.Rebase => new[] { "pull", "--rebase", "--progress" },
            _ => new[] { "pull", "--ff-only", "--progress" },
        };
        await _runner.RunAsync(repoPath, arguments, cancellationToken: cancellationToken, onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task PushAsync(
        string repoPath,
        string? branchName = null,
        string? upstream = null,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        if (string.IsNullOrWhiteSpace(upstream) && !string.IsNullOrWhiteSpace(branchName))
        {
            await _runner.RunAsync(
                repoPath,
                ["push", "-u", "origin", branchName],
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
            return;
        }

        await _runner.RunAsync(
            repoPath,
            ["push", "--progress"],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task ForcePushWithLeaseAsync(string repoPath, CancellationToken cancellationToken = default, Action<string>? onOutput = null)
    {
        await _runner.RunAsync(
            repoPath,
            ["push", "--force-with-lease", "--progress"],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public static string? ToWebUrl(string? remoteUrl)
    {
        if (string.IsNullOrWhiteSpace(remoteUrl))
        {
            return null;
        }

        var url = remoteUrl.Trim();

        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return TrimGitSuffix(url);
        }

        if (url.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
        {
            var rest = url[4..];
            var colon = rest.IndexOf(':');
            if (colon > 0)
            {
                return TrimGitSuffix($"https://{rest[..colon]}/{rest[(colon + 1)..]}");
            }
        }

        if (url.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase))
        {
            var rest = url[6..];
            var at = rest.IndexOf('@');
            if (at >= 0)
            {
                rest = rest[(at + 1)..];
            }

            var slash = rest.IndexOf('/');
            if (slash > 0)
            {
                return TrimGitSuffix($"https://{rest[..slash]}/{rest[(slash + 1)..]}");
            }
        }

        return null;
    }

    private static string TrimGitSuffix(string url)
    {
        var trimmed = url.TrimEnd('/');
        return trimmed.EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }
}
