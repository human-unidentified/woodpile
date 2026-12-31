using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Stops a command that loses the changes of a file marked assume-unchanged. git does not show them and no stash
/// saves them, but "git stash", "git reset --hard", "git rebase --abort" and a merge that changes the file write over them.
/// git keeps a skip-worktree file, and an autostash keeps both kinds.
/// </summary>
internal sealed class HiddenEditCheck
{
    private const string SymlinkMode = "120000";
    private const string SubmoduleMode = "160000";
    private const int NamedFiles = 5;

    private readonly GitRunner _runner;

    public HiddenEditCheck(GitRunner runner)
    {
        _runner = runner;
    }

    /// <summary>For a hard reset, and for a stash, which does one.</summary>
    public async Task ForHardResetAsync(string repoPath, CancellationToken cancellationToken)
    {
        if (await ReadResetRefusalAsync(repoPath, cancellationToken).ConfigureAwait(false) is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }
    }

    public async Task ForAbortAsync(string repoPath, RepoState state, CancellationToken cancellationToken)
    {
        if (state == RepoState.Rebasing)
        {
            await ForHardResetAsync(repoPath, cancellationToken).ConfigureAwait(false);
        }
        else if (await new OverwriteCheck(_runner).ReadAbortTargetAsync(repoPath, state, cancellationToken).ConfigureAwait(false) is { } target)
        {
            // "git am --abort" first resets to HEAD, then goes back to ORIG_HEAD.
            string[] commits = state == RepoState.ApplyingPatches ? ["HEAD", target] : [target];
            await ForMergeResetAsync(repoPath, commits, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task ForSkipAsync(string repoPath, RepoState state, CancellationToken cancellationToken) =>
        state == RepoState.Rebasing
            ? ForHardResetAsync(repoPath, cancellationToken)
            : ForMergeResetAsync(repoPath, ["HEAD"], cancellationToken);

    /// <returns>Why a stash or a hard reset cannot run now, or null.</returns>
    public async Task<string?> ReadResetRefusalAsync(string repoPath, CancellationToken cancellationToken)
    {
        var marked = await ReadMarkedAsync(repoPath, cancellationToken).ConfigureAwait(false);
        return await ReadRefusalAsync(repoPath, marked, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>For a merge or a squash merge. A rebase keeps the marked files.</summary>
    public async Task ForMergeAsync(string repoPath, string revision, CancellationToken cancellationToken)
    {
        var marked = await ReadMarkedAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (marked.Count == 0)
        {
            return;
        }

        var written = await ReadWrittenAsync(repoPath, revision, marked, cancellationToken).ConfigureAwait(false);
        if (await ReadRefusalAsync(repoPath, written, cancellationToken).ConfigureAwait(false) is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }
    }

    // "git reset --merge" keeps a marked file that it does not write. For one that it writes, git refuses and does not
    // say how to go on.
    private async Task ForMergeResetAsync(string repoPath, string[] commits, CancellationToken cancellationToken)
    {
        var marked = await ReadMarkedAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (marked.Count == 0)
        {
            return;
        }

        var written = new HashSet<string>(StringComparer.Ordinal);
        foreach (var commit in commits)
        {
            // "git am" can run on a branch with no commits.
            var diff = await RunAsync(
                repoPath,
                ["diff-index", "--cached", "--no-renames", "--name-only", "-z", commit, "--"],
                null,
                cancellationToken,
                throwOnError: false).ConfigureAwait(false);
            written.UnionWith(diff.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries));
        }

        var lost = marked.Where(entry => written.Contains(entry.Path)).ToList();
        if (await ReadRefusalAsync(repoPath, lost, cancellationToken).ConfigureAwait(false) is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }
    }

    private async Task<List<Entry>> ReadMarkedAsync(string repoPath, CancellationToken cancellationToken)
    {
        var files = await RunAsync(repoPath, ["ls-files", "-v", "-s", "-z"], null, cancellationToken).ConfigureAwait(false);
        var marked = new List<Entry>();
        // "<tag> <mode> <sha> <stage>TAB<path>". "h" is assume-unchanged without skip-worktree.
        foreach (var line in files.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(line => line[0] == 'h'))
        {
            var parts = line.Split('\t', 2);
            var fields = parts[0].Split(' ');
            marked.Add(new Entry(fields[1], fields[2], parts[1]));
        }

        return marked;
    }

    private async Task<List<Entry>> ReadWrittenAsync(
        string repoPath,
        string revision,
        List<Entry> marked,
        CancellationToken cancellationToken)
    {
        var theirs = await RunAsync(
            repoPath,
            ["diff", "--name-only", "--no-renames", "-z", "--end-of-options", $"HEAD...{revision}", "--"],
            null,
            cancellationToken,
            throwOnError: false).ConfigureAwait(false);
        // git itself refuses a merge without a common commit, and a branch with no commit only fast-forwards.
        if (theirs.ExitCode != 0)
        {
            return [];
        }

        var changed = theirs.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        if (changed.Count > 0 && marked.Any(entry => !changed.Contains(entry.Path)))
        {
            // The merge writes their change into a file that our side renamed.
            var ours = await RunAsync(
                repoPath,
                ["diff", "--name-status", "--find-renames", "-z", "--end-of-options", $"{revision}...HEAD", "--"],
                null,
                cancellationToken).ConfigureAwait(false);
            var fields = ours.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
            for (var index = 0; index + 1 < fields.Length; index += 2)
            {
                if (fields[index][0] == 'R')
                {
                    if (changed.Contains(fields[index + 1]))
                    {
                        changed.Add(fields[index + 2]);
                    }

                    index++;
                }
            }
        }

        return marked.Where(entry => changed.Contains(entry.Path)).ToList();
    }

    private async Task<string?> ReadRefusalAsync(string repoPath, List<Entry> marked, CancellationToken cancellationToken)
    {
        var lost = new List<string>();
        var files = new List<Entry>();
        foreach (var entry in marked)
        {
            var full = Path.Combine(repoPath, entry.Path);
            var file = new FileInfo(full);
            if (file.LinkTarget is { } target)
            {
                if (entry.Mode != SymlinkMode || !await IsTargetAsync(repoPath, entry.Sha, target, cancellationToken).ConfigureAwait(false))
                {
                    lost.Add(entry.Path);
                }
            }
            else if (file.Exists)
            {
                files.Add(entry);
            }
            // A folder took the place of the file, or a file the place of a folder above it.
            else if (Directory.Exists(full)
                ? entry.Mode != SubmoduleMode && Directory.EnumerateFileSystemEntries(full).Any()
                : IsBelowFile(repoPath, entry.Path))
            {
                lost.Add(entry.Path);
            }
        }

        // A file that git committed with CRLF differs after the filters, but its bytes are the committed ones.
        var differing = await ReadDifferingAsync(repoPath, files, [], cancellationToken).ConfigureAwait(false);
        differing = await ReadDifferingAsync(repoPath, differing, ["--no-filters"], cancellationToken).ConfigureAwait(false);
        lost.AddRange(differing.Select(entry => entry.Path));
        if (lost.Count == 0)
        {
            return null;
        }

        lost.Sort(StringComparer.Ordinal);
        var more = lost.Count > NamedFiles ? $" and {lost.Count - NamedFiles} more" : string.Empty;
        return "No files were changed. These files are marked assume-unchanged, and their changes would be lost: "
            + $"{string.Join(", ", lost.Take(NamedFiles))}{more}. "
            + "Run \"git update-index --no-assume-unchanged <file>\" for each of them, then try again.";
    }

    private async Task<List<Entry>> ReadDifferingAsync(
        string repoPath,
        List<Entry> files,
        string[] options,
        CancellationToken cancellationToken)
    {
        if (files.Count == 0)
        {
            return files;
        }

        var result = await RunAsync(
            repoPath,
            ["hash-object", .. options, "--stdin-paths"],
            string.Concat(files.Select(entry => entry.Path + "\n")),
            cancellationToken).ConfigureAwait(false);
        var hashes = result.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        return files.Where((entry, index) => hashes[index] != entry.Sha).ToList();
    }

    private async Task<bool> IsTargetAsync(string repoPath, string sha, string target, CancellationToken cancellationToken)
    {
        var blob = await RunAsync(repoPath, ["cat-file", "blob", sha], null, cancellationToken).ConfigureAwait(false);
        return blob.StandardOutput == (OperatingSystem.IsWindows() ? target.Replace('\\', '/') : target);
    }

    private static bool IsBelowFile(string repoPath, string path)
    {
        for (var end = path.IndexOf('/'); end > 0; end = path.IndexOf('/', end + 1))
        {
            if (File.Exists(Path.Combine(repoPath, path[..end])))
            {
                return true;
            }
        }

        return false;
    }

    private Task<GitResult> RunAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        string? standardInput,
        CancellationToken cancellationToken,
        bool throwOnError = true) =>
        _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = throwOnError, StandardInput = standardInput },
            cancellationToken: cancellationToken);

    private sealed record Entry(string Mode, string Sha, string Path);
}
