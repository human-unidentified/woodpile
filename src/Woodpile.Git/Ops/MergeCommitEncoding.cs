using System.Text;
using System.Text.Unicode;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// git writes the message of a new merge commit without conversion, but labels it with i18n.commitEncoding.
/// A UTF-8 name or line then becomes unreadable, so git runs as UTF-8. It runs as configured when the message
/// can also have other bytes, or when the setting is not set.
/// </summary>
internal sealed class MergeCommitEncoding
{
    private static readonly string[] AsUtf8 = ["-c", "i18n.commitEncoding=UTF-8"];

    private readonly GitRunner _runner;

    public MergeCommitEncoding(GitRunner runner)
    {
        _runner = runner;
    }

    /// <returns>The arguments that go before "merge".</returns>
    public async Task<string[]> ForMergeAsync(string repoPath, string branchName, CancellationToken cancellationToken)
    {
        if (!await IsSetAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            return [];
        }

        var current = await ReadCurrentBranchAsync(repoPath, cancellationToken).ConfigureAwait(false);
        return await ForNamesAsync(repoPath, current, [current, branchName], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>For a pull that merges.</summary>
    /// <param name="remote">The remote, or null for the upstream of the current branch.</param>
    /// <returns>The arguments that go before "pull".</returns>
    public async Task<string[]> ForPullAsync(string repoPath, string? remote, string? remoteBranch, CancellationToken cancellationToken)
    {
        if (!await IsSetAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            return [];
        }

        var current = await ReadCurrentBranchAsync(repoPath, cancellationToken).ConfigureAwait(false);
        remote ??= await ReadConfigAsync(repoPath, $"branch.{current}.remote", cancellationToken).ConfigureAwait(false) ?? string.Empty;
        remoteBranch ??= await ReadConfigAsync(repoPath, $"branch.{current}.merge", cancellationToken).ConfigureAwait(false) ?? string.Empty;
        var url = await ReadAsync(repoPath, ["remote", "get-url", "--", remote], cancellationToken).ConfigureAwait(false);
        return await ForNamesAsync(repoPath, current, [current, remote, remoteBranch, url.StandardOutput], cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>For the commit that ends a merge with the message that git prepared.</summary>
    /// <returns>
    /// The arguments that go before "commit", and whether "--cleanup=strip" gives the message of
    /// "git merge --continue". Both are off when the setting is not set.
    /// </returns>
    public async Task<(string[] Prefix, bool Strip)> ForContinueAsync(string repoPath, CancellationToken cancellationToken)
    {
        if (!await IsSetAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            return ([], false);
        }

        var comment = await ReadCommentStringAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var strip = comment != "auto"
            && await ReadConfigAsync(repoPath, "commit.cleanup", cancellationToken).ConfigureAwait(false) is null or "strip" or "default";
        var prefix = await IsPreparedUtf8Async(repoPath, comment == "auto" ? "#" : comment, cancellationToken).ConfigureAwait(false)
            ? AsUtf8
            : [];
        return (prefix, strip);
    }

    private async Task<string[]> ForNamesAsync(string repoPath, string current, string[] names, CancellationToken cancellationToken)
    {
        // A list of commits copies their subjects in the stored bytes.
        return names.All(name => Ascii.IsValid(name))
            || await HasCommitListAsync(repoPath, current, cancellationToken).ConfigureAwait(false)
                ? []
                : AsUtf8;
    }

    // True when a line is non-ASCII UTF-8 and no line has other bytes. git removes the comment lines,
    // which can name files in UTF-8.
    private async Task<bool> IsPreparedUtf8Async(string repoPath, string comment, CancellationToken cancellationToken)
    {
        var gitDir = (await ReadAsync(repoPath, ["rev-parse", "--absolute-git-dir"], cancellationToken).ConfigureAwait(false))
            .StandardOutput.Trim();
        var prefix = Encoding.UTF8.GetBytes(comment);
        var hasUtf8 = false;
        foreach (var name in new[] { "MERGE_MSG", "SQUASH_MSG" })
        {
            var path = Path.Combine(gitDir, name);
            if (!File.Exists(path))
            {
                continue;
            }

            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            foreach (var range in bytes.AsSpan().Split((byte)'\n'))
            {
                var line = bytes.AsSpan(range);
                if (line.StartsWith(prefix) || Ascii.IsValid(line))
                {
                    continue;
                }

                if (!Utf8.IsValid(line))
                {
                    return false;
                }

                hasUtf8 = true;
            }
        }

        return hasUtf8;
    }

    private async Task<bool> IsSetAsync(string repoPath, CancellationToken cancellationToken) =>
        await new StoredMessageReader(_runner).ReadOwnEncodingAsync(repoPath, cancellationToken).ConfigureAwait(false) is not null;

    private async Task<bool> HasCommitListAsync(string repoPath, string current, CancellationToken cancellationToken)
    {
        var options = await ReadConfigAsync(repoPath, $"branch.{current}.mergeoptions", cancellationToken).ConfigureAwait(false);
        if (options?.Contains("--log", StringComparison.Ordinal) == true)
        {
            return true;
        }

        foreach (var key in new[] { "merge.log", "merge.summary" })
        {
            var value = await ReadConfigAsync(repoPath, key, cancellationToken).ConfigureAwait(false);
            if (value?.ToLowerInvariant() is not (null or "false" or "no" or "off" or "0"))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<string> ReadCurrentBranchAsync(string repoPath, CancellationToken cancellationToken) =>
        (await ReadSettingAsync(repoPath, ["symbolic-ref", "--short", "-q", "HEAD"], cancellationToken).ConfigureAwait(false))
            .StandardOutput.Trim();

    private async Task<string> ReadCommentStringAsync(string repoPath, CancellationToken cancellationToken)
    {
        // The last of the two keys wins in git.
        var result = await ReadSettingAsync(repoPath, ["config", "--get-regexp", "^core\\.comment(char|string)$"], cancellationToken).ConfigureAwait(false);
        var last = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.TrimEnd('\r');
        var value = last?[(last.IndexOf(' ') + 1)..];
        return value is null or "" ? "#" : value;
    }

    private async Task<string?> ReadConfigAsync(string repoPath, string key, CancellationToken cancellationToken)
    {
        var result = await ReadSettingAsync(repoPath, ["config", "--get", key], cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    // "git config" answers a key that is not set with exit code 1, "symbolic-ref -q" a detached HEAD.
    private Task<GitResult> ReadSettingAsync(string repoPath, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken);

    private Task<GitResult> ReadAsync(string repoPath, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken);
}
