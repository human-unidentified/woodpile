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
            name = await ResolveRemoteAsync(repoPath, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["remote", "get-url", name],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return result.StandardOutput.Trim();
    }

    public async Task<string?> ResolveRemoteAsync(
        string repoPath,
        string? preferredRemote = null,
        string? upstream = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["remote"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var remotes = result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(name => name.Length > 0)
            .ToList();

        if (remotes.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(upstream))
        {
            var slash = upstream.IndexOf('/');
            if (slash > 0)
            {
                var upstreamRemote = upstream[..slash];
                var match = remotes.FirstOrDefault(remote => string.Equals(remote, upstreamRemote, StringComparison.Ordinal));
                if (match is not null)
                {
                    return match;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(preferredRemote))
        {
            var preferred = preferredRemote.Trim();
            var match = remotes.FirstOrDefault(remote => string.Equals(remote, preferred, StringComparison.Ordinal));
            if (match is not null)
            {
                return match;
            }
        }

        return remotes[0];
    }

    public async Task FastForwardAsync(
        string repoPath,
        string remote,
        string remoteBranch,
        string localBranch,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(remote))
        {
            throw new ArgumentException("Remote name is required.", nameof(remote));
        }

        if (string.IsNullOrWhiteSpace(remoteBranch))
        {
            throw new ArgumentException("Remote branch name is required.", nameof(remoteBranch));
        }

        if (string.IsNullOrWhiteSpace(localBranch))
        {
            throw new ArgumentException("Local branch name is required.", nameof(localBranch));
        }

        await _runner.RunAsync(
            repoPath,
            ["fetch", remote, $"{remoteBranch}:{localBranch}"],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task DeleteBranchAsync(
        string repoPath,
        string remote,
        string branchName,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(remote))
        {
            throw new ArgumentException("Remote name is required.", nameof(remote));
        }

        if (string.IsNullOrWhiteSpace(branchName))
        {
            throw new ArgumentException("Branch name is required.", nameof(branchName));
        }

        await _runner.RunAsync(
            repoPath,
            ["push", remote, "--delete", branchName],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task FetchWithOptionsAsync(
        string repoPath,
        FetchOptions options,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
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
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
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
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);

        if (result.ExitCode != 0 && result.ExitCode != 1)
        {
            throw new GitException(_runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
        }

        return result;
    }

    public async Task PushWithOptionsAsync(
        string repoPath,
        PushOptions options,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "push", "--progress" };
        if (options.ForcePush)
        {
            arguments.Add("--force-with-lease");
            arguments.Add("--force-if-includes");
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
            cancellationToken: cancellationToken).ConfigureAwait(false);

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

    public async Task FetchAsync(
        string repoPath,
        Action<string>? onOutput = null,
        IReadOnlyDictionary<string, string>? additionalEnvironment = null,
        CancellationToken cancellationToken = default)
    {
        var options = additionalEnvironment is null
            ? null
            : new GitOptions { AdditionalEnvironment = additionalEnvironment };
        await _runner.RunAsync(
            repoPath,
            ["fetch", "--all", "--prune", "--progress"],
            options,
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    public async Task PullAsync(
        string repoPath,
        PullStrategy strategy,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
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
        Action<string>? onOutput = null,
        string? preferredRemote = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(upstream) && !string.IsNullOrWhiteSpace(branchName))
        {
            var remote = await ResolveRemoteAsync(repoPath, preferredRemote, upstream, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(remote))
            {
                throw new InvalidOperationException("No remote repository configured.");
            }

            await _runner.RunAsync(
                repoPath,
                ["push", "-u", remote, branchName],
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

    public async Task ForcePushWithLeaseAsync(string repoPath, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        await _runner.RunAsync(
            repoPath,
            ["push", "--force-with-lease", "--force-if-includes", "--progress"],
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
            return TrimGitSuffix(StripUserInfo(url));
        }

        if (url.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase))
        {
            var rest = url[6..];
            var slash = rest.IndexOf('/');
            if (slash <= 0)
            {
                return null;
            }

            var authority = rest[..slash];
            var at = authority.LastIndexOf('@');
            if (at >= 0)
            {
                authority = authority[(at + 1)..];
            }

            var colon = authority.IndexOf(':');
            if (colon >= 0)
            {
                authority = authority[..colon];
            }

            return ToWebUrlForHost(authority, rest[(slash + 1)..]);
        }

        if (!url.Contains("://", StringComparison.Ordinal))
        {
            var colon = url.IndexOf(':');
            if (colon > 1)
            {
                var prefix = url[..colon];
                if (!prefix.Contains('/'))
                {
                    var at = prefix.LastIndexOf('@');
                    var host = at >= 0 ? prefix[(at + 1)..] : prefix;
                    if (host.Length > 0 && (at >= 0 || host.Contains('.')))
                    {
                        return ToWebUrlForHost(host, url[(colon + 1)..]);
                    }
                }
            }
        }

        return null;
    }

    private static string ToWebUrlForHost(string host, string path)
    {
        var normalizedPath = path.TrimStart('/');
        if (host.Equals("ssh.dev.azure.com", StringComparison.OrdinalIgnoreCase)
            && normalizedPath.StartsWith("v3/", StringComparison.OrdinalIgnoreCase))
        {
            var remainder = normalizedPath[3..];
            var first = remainder.IndexOf('/');
            var second = first >= 0 ? remainder.IndexOf('/', first + 1) : -1;
            if (first > 0 && second > first + 1)
            {
                var org = remainder[..first];
                var project = remainder[(first + 1)..second];
                var repo = remainder[(second + 1)..];
                return TrimGitSuffix($"https://dev.azure.com/{org}/{project}/_git/{repo}");
            }
        }

        return TrimGitSuffix($"https://{host}/{normalizedPath}");
    }

    public static string ToPullRequestUrl(string webUrl, string sourceBranch, string baseBranch)
    {
        if (string.IsNullOrWhiteSpace(webUrl))
        {
            return string.Empty;
        }

        var web = TrimGitSuffix(webUrl.Trim());
        var source = Uri.EscapeDataString(sourceBranch);
        var target = Uri.EscapeDataString(baseBranch);
        if (!Uri.TryCreate(web, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return web;
        }

        var host = uri.Host;
        var path = uri.AbsolutePath;
        var hasGitPath = path.Contains("/_git/", StringComparison.OrdinalIgnoreCase);
        var isAzureHost = host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase)
            || host.Equals("visualstudio.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase);
        if (isAzureHost || hasGitPath)
        {
            return $"{web}/pullrequestcreate?sourceRef={source}&targetRef={target}";
        }

        if (host.Contains("gitlab.", StringComparison.OrdinalIgnoreCase))
        {
            return $"{web}/-/merge_requests/new?merge_request[source_branch]={source}&merge_request[target_branch]={target}";
        }

        if (host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            return $"{web}/compare/{target}...{source}?expand=1";
        }

        return web;
    }

    private static string StripUserInfo(string url)
    {
        var schemeEnd = url.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return url;
        }

        var authorityStart = schemeEnd + 3;
        var slash = url.IndexOf('/', authorityStart);
        var authorityEnd = slash < 0 ? url.Length : slash;
        var at = url.LastIndexOf('@', authorityEnd - 1);
        return at < authorityStart
            ? url
            : url[..authorityStart] + url[(at + 1)..];
    }

    private static string TrimGitSuffix(string url)
    {
        var trimmed = url.TrimEnd('/');
        return trimmed.EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }
}
