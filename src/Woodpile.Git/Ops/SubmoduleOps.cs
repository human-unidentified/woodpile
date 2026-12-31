using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class SubmoduleOps
{
    // In literal pathspec mode git finds no match for the patterns of "submodule.active".
    private static readonly GitOptions NoLiteralPathspecs =
        new() { AdditionalEnvironment = new Dictionary<string, string> { ["GIT_LITERAL_PATHSPECS"] = "0" } };

    private readonly GitRunner _runner;

    public SubmoduleOps(GitRunner runner)
    {
        _runner = runner;
    }

    /// <inheritdoc cref="SubmoduleLossReader.ReadLostHeadsAsync(string, CancellationToken)"/>
    public Task<IReadOnlyList<SubmoduleHead>> ReadLostHeadsAsync(string repoPath, CancellationToken cancellationToken = default) =>
        new SubmoduleLossReader(_runner).ReadLostHeadsAsync(repoPath, cancellationToken);

    /// <summary>
    /// Initializes and updates the submodules one by one. A submodule whose files the update would lose stays as it is,
    /// and the error at the end names it. Ask about the commits of <see cref="ReadLostHeadsAsync"/> before this call.
    /// </summary>
    public async Task UpdateCheckedAsync(string repoPath, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        if (await new SubmoduleUpdater(_runner, manual: true, onOutput).UpdateAsync(repoPath, cancellationToken).ConfigureAwait(false) is { } problems)
        {
            throw new InvalidOperationException($"Some submodules were not updated: {problems}");
        }
    }

    /// <summary>For a new worktree, where the submodules have nothing to lose.</summary>
    public async Task UpdateAsync(
        string repoPath,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        await _runner.RunAsync(
            repoPath,
            ["submodule", "update", "--init", "--recursive"],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    internal Task InitAsync(string repoPath, Action<string>? onOutput, CancellationToken cancellationToken) =>
        _runner.RunAsync(
            repoPath,
            ["submodule", "init"],
            NoLiteralPathspecs,
            cancellationToken: cancellationToken,
            onOutput: onOutput);

    /// <summary>Updates one submodule without its nested submodules.</summary>
    internal Task UpdateOneAsync(string repoPath, string path, Action<string>? onOutput, CancellationToken cancellationToken) =>
        _runner.RunAsync(
            repoPath,
            // "submodule.recurse" also moves the nested submodules, before their own checks.
            ["-c", "submodule.recurse=false", "submodule", "update", "--", $":(literal){path}"],
            NoLiteralPathspecs,
            cancellationToken: cancellationToken,
            onOutput: onOutput);

    public async Task<bool> IsSubmoduleAsync(
        string repoPath,
        string path,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["ls-files", "-s", "--", path],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            && result.StandardOutput.TrimStart().StartsWith("160000 ", StringComparison.Ordinal);
    }

    /// <summary>The given paths that are submodules in the index.</summary>
    public async Task<IReadOnlyList<string>> ReadSubmodulePathsAsync(
        string repoPath,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["ls-files", "-s", "-z", "--", .. paths],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var wanted = paths.ToHashSet(StringComparer.Ordinal);
        return
        [
            .. result.StandardOutput
                .Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Where(entry => entry.StartsWith("160000 ", StringComparison.Ordinal))
                .Select(entry => entry[(entry.IndexOf('\t') + 1)..])
                .Where(wanted.Contains),
        ];
    }

    /// <summary>Also true when the commit removed the submodule at this path.</summary>
    public async Task<bool> IsSubmoduleAtAsync(
        string repoPath,
        string sha,
        string path,
        CancellationToken cancellationToken = default)
    {
        foreach (var revision in new[] { sha, sha + "^" })
        {
            var result = await _runner.RunAsync(
                repoPath,
                ["ls-tree", revision, "--", path],
                new GitOptions { BackgroundRead = true, ThrowOnError = false },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.StandardOutput.Length > 0)
            {
                return result.StandardOutput.StartsWith("160000 ", StringComparison.Ordinal);
            }
        }

        return false;
    }

    public async Task<SubmoduleChange> ReadChangeAsync(
        string repoPath,
        string path,
        bool staged,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "diff" };
        if (staged)
        {
            arguments.Add("--cached");
        }

        arguments.Add("--raw");
        arguments.Add("--");
        arguments.Add(path);
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var line = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.TrimEnd('\r') ?? string.Empty;
        var tab = line.IndexOf('\t');
        var metadata = tab >= 0 ? line[..tab] : line;
        var parts = metadata.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var oldSha = parts.Length > 2 ? parts[2] : string.Empty;
        var newSha = parts.Length > 3 ? parts[3] : string.Empty;

        var commits = new List<string>();
        var submodulePath = Path.Combine(repoPath, path.Replace('/', Path.DirectorySeparatorChar));
        // Git reports the new side of an unstaged change as all zeros. The real value is HEAD of the submodule.
        if (!staged && oldSha.Length > 0 && newSha.Length > 0 && newSha.Trim('0').Length == 0
            && Directory.Exists(submodulePath))
        {
            var head = await _runner.RunAsync(
                submodulePath,
                new[] { "rev-parse", "HEAD" },
                new GitOptions { BackgroundRead = true, ThrowOnError = false },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (head.ExitCode == 0 && head.StandardOutput.Trim().Length > 0)
            {
                newSha = head.StandardOutput.Trim();
            }
        }

        if (!string.IsNullOrEmpty(oldSha) && !string.IsNullOrEmpty(newSha)
            && oldSha.Trim('0').Length > 0 && newSha.Trim('0').Length > 0
            && Directory.Exists(submodulePath))
        {
            try
            {
                var log = await _runner.RunAsync(
                    submodulePath,
                    new[] { "log", "--no-show-signature", "--encoding=UTF-8", "--oneline", $"{oldSha}..{newSha}" },
                    new GitOptions { BackgroundRead = true, ThrowOnError = false },
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (log.ExitCode == 0)
                {
                    commits.AddRange(log.StandardOutput
                        .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                        .Select(entry => entry.TrimEnd('\r')));
                }
            }
            catch (GitException)
            {
            }
        }

        return new SubmoduleChange(oldSha, newSha, commits);
    }
}
