using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class SubmoduleOps
{
    private readonly GitRunner _runner;

    public SubmoduleOps(GitRunner runner)
    {
        _runner = runner;
    }

    /// <summary>
    /// The submodules, also nested ones, that an update moves away from a commit that no branch, tag or other ref has.
    /// </summary>
    /// <returns>Each submodule with that commit.</returns>
    public async Task<IReadOnlyList<SubmoduleInfo>> ReadLostHeadsAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var worktrees = new WorktreeOps(_runner);
        var moved = new List<string>();
        var lost = new List<SubmoduleInfo>();
        // git lists a submodule before its nested ones.
        foreach (var submodule in await new SubmoduleParser(_runner).ReadAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            // Another commit of the parent can have another commit of the nested submodule.
            var parentMoves = moved.Any(parent => submodule.Path.StartsWith(parent + "/", StringComparison.Ordinal));
            if (submodule.State != SubmoduleState.Modified && !(parentMoves && submodule.State == SubmoduleState.Ok))
            {
                continue;
            }

            moved.Add(submodule.Path);
            var path = Path.GetFullPath(Path.Combine(repoPath, submodule.Path));
            if (await worktrees.ReadLostHeadAsync(path, path, cancellationToken).ConfigureAwait(false) is { } head)
            {
                lost.Add(submodule with { Sha = head });
            }
        }

        return lost;
    }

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
