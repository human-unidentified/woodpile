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
