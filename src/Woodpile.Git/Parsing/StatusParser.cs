using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Parsing;

public sealed class StatusParser
{
    private readonly GitRunner _runner;

    public StatusParser(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<RepoStatus> ReadStatusAsync(
        string repoPath,
        bool ignoreDirtySubmodules = false,
        string? gitDir = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "status", "--porcelain=v2", "-z", "--branch" };
        if (ignoreDirtySubmodules)
        {
            arguments.Add("--ignore-submodules=dirty");
        }

        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var resolvedGitDir = await ResolveGitDirAsync(repoPath, gitDir, cancellationToken).ConfigureAwait(false);
        var state = await ReadStateAsync(repoPath, resolvedGitDir, cancellationToken).ConfigureAwait(false);
        var status = Parse(result.StandardOutput, state) with
        {
            OperationIdentity = await new OperationIdentityReader(_runner).ReadAsync(repoPath, resolvedGitDir, state, cancellationToken).ConfigureAwait(false),
        };
        if (state == RepoState.Clean)
        {
            return status;
        }

        var operation = await new OperationInfoReader(_runner).ReadAsync(repoPath, state, resolvedGitDir, cancellationToken).ConfigureAwait(false);
        return status with { Operation = operation };
    }

    public async Task<IReadOnlyList<string>> ReadUntrackedFilesAsync(
        string repoPath,
        string folderPath,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["ls-files", "--others", "--exclude-standard", "-z", "--", folderPath],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return result.StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private async Task<string> ResolveGitDirAsync(string repoPath, string? gitDir, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(gitDir))
        {
            return Path.GetFullPath(gitDir);
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--git-dir"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var gitDirText = result.StandardOutput.Trim();
        return Path.IsPathRooted(gitDirText)
            ? gitDirText
            : Path.GetFullPath(Path.Combine(repoPath, gitDirText));
    }

    public async Task<RepoState> ReadStateAsync(
        string repoPath,
        string? gitDir = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedGitDir = await ResolveGitDirAsync(repoPath, gitDir, cancellationToken).ConfigureAwait(false);

        // "git am" and "git rebase --apply" share the folder. "am" can also run while a rebase is stopped.
        if (File.Exists(Path.Combine(resolvedGitDir, "rebase-apply", "applying")))
        {
            return RepoState.ApplyingPatches;
        }

        if (Directory.Exists(Path.Combine(resolvedGitDir, "rebase-merge"))
            || Directory.Exists(Path.Combine(resolvedGitDir, "rebase-apply")))
        {
            return RepoState.Rebasing;
        }

        if (File.Exists(Path.Combine(resolvedGitDir, "MERGE_HEAD")))
        {
            return RepoState.Merging;
        }

        if (File.Exists(Path.Combine(resolvedGitDir, "CHERRY_PICK_HEAD")))
        {
            return RepoState.CherryPicking;
        }

        if (File.Exists(Path.Combine(resolvedGitDir, "REVERT_HEAD")))
        {
            return RepoState.Reverting;
        }

        if (File.Exists(Path.Combine(resolvedGitDir, "BISECT_LOG")))
        {
            return RepoState.Bisecting;
        }

        return RepoState.Clean;
    }

    /// <summary>
    /// True while a cherry-pick or revert of several commits is not finished. After a manual commit of a conflict
    /// there is no CHERRY_PICK_HEAD or REVERT_HEAD, and <see cref="ReadStateAsync"/> says Clean.
    /// </summary>
    public async Task<bool> HasPendingSequenceAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        var gitDir = await ResolveGitDirAsync(repoPath, null, cancellationToken).ConfigureAwait(false);
        return File.Exists(Path.Combine(gitDir, "sequencer", "todo"));
    }

    public static RepoStatus Parse(string output, RepoState state = RepoState.Clean)
    {
        string? branch = null;
        string? upstream = null;
        var ahead = 0;
        var behind = 0;
        var hasNoCommits = false;
        var changes = new List<FileChange>();
        var tokens = output.Split('\0');

        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (token.Length == 0)
            {
                continue;
            }

            if (token == "# branch.oid (initial)")
            {
                hasNoCommits = true;
            }
            else if (token.StartsWith("# branch.head ", StringComparison.Ordinal))
            {
                var head = token["# branch.head ".Length..];
                branch = head == "(detached)" ? null : head;
            }
            else if (token.StartsWith("# branch.upstream ", StringComparison.Ordinal))
            {
                upstream = token["# branch.upstream ".Length..];
            }
            else if (token.StartsWith("# branch.ab ", StringComparison.Ordinal))
            {
                ParseAheadBehind(token["# branch.ab ".Length..], out ahead, out behind);
            }
            else if (token.StartsWith("1 ", StringComparison.Ordinal))
            {
                var (fields, path) = SplitFields(token, 8);
                if (fields is null || path is null)
                {
                    continue;
                }

                AddXYChanges(changes, fields, path, null, token[..^path.Length]);
            }
            else if (token.StartsWith("2 ", StringComparison.Ordinal))
            {
                var (fields, path) = SplitFields(token, 9);
                var oldPath = i + 1 < tokens.Length ? tokens[++i] : null;
                if (fields is null || path is null)
                {
                    continue;
                }

                AddXYChanges(changes, fields, path, oldPath, token[..^path.Length]);
            }
            else if (token.StartsWith("u ", StringComparison.Ordinal))
            {
                var (fields, path) = SplitFields(token, 10);
                if (fields is null || path is null)
                {
                    continue;
                }

                changes.Add(new FileChange(path, null, FileChangeStatus.Unmerged, IsStaged: false)
                {
                    IsSubmodule = IsSubmodule(fields),
                    Version = token[..^path.Length],
                });
            }
            else if (token.StartsWith("? ", StringComparison.Ordinal))
            {
                changes.Add(new FileChange(token[2..], null, FileChangeStatus.Untracked, IsStaged: false));
            }
        }

        return new RepoStatus(branch, upstream, ahead, behind, changes, state) { HasNoCommits = hasNoCommits };
    }

    // The third field is "N..." for a file and "S" with three flags for a submodule.
    private static bool IsSubmodule(string[] fields) => fields[2].StartsWith('S');

    private static void AddXYChanges(
        List<FileChange> changes,
        string[] fields,
        string path,
        string? oldPath,
        string version)
    {
        var xy = fields[1];
        if (xy.Length < 2)
        {
            return;
        }

        var staged = MapStatus(xy[0]);
        if (staged is not null)
        {
            changes.Add(new FileChange(
                path,
                staged is FileChangeStatus.Renamed or FileChangeStatus.Copied ? oldPath : null,
                staged.Value,
                IsStaged: true)
            {
                IsSubmodule = IsSubmodule(fields),
                Version = version,
            });
        }

        var unstaged = MapStatus(xy[1]);
        if (unstaged is not null)
        {
            changes.Add(new FileChange(
                path,
                null,
                unstaged.Value,
                IsStaged: false)
            {
                MovedFrom = unstaged == FileChangeStatus.Renamed ? oldPath : null,
                IsSubmodule = IsSubmodule(fields),
                Version = version,
            });
        }
    }

    private static FileChangeStatus? MapStatus(char value) => value switch
    {
        'M' => FileChangeStatus.Modified,
        'A' => FileChangeStatus.Added,
        'D' => FileChangeStatus.Deleted,
        'R' => FileChangeStatus.Renamed,
        'C' => FileChangeStatus.Copied,
        'T' => FileChangeStatus.TypeChanged,
        'U' => FileChangeStatus.Unmerged,
        _ => null,
    };

    private static (string[]? Fields, string? Path) SplitFields(string token, int fieldCount)
    {
        var fields = new string[fieldCount];
        var start = 0;

        for (var i = 0; i < fieldCount; i++)
        {
            var separator = token.IndexOf(' ', start);
            if (separator < 0)
            {
                return (null, null);
            }

            fields[i] = token[start..separator];
            start = separator + 1;
        }

        return (fields, token[start..]);
    }

    private static void ParseAheadBehind(string value, out int ahead, out int behind)
    {
        ahead = 0;
        behind = 0;

        foreach (var part in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length < 2)
            {
                continue;
            }

            if (part[0] == '+' && int.TryParse(part.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var aheadValue))
            {
                ahead = aheadValue;
            }
            else if (part[0] == '-' && int.TryParse(part.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var behindValue))
            {
                behind = behindValue;
            }
        }
    }
}
