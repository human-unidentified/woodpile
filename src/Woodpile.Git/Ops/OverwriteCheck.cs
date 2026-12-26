using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Stops an operation that would write over a file that git has no copy of. git itself refuses this for an untracked
/// file, but it replaces an ignored one, and only "git switch" and a fast-forward have an option against that.
/// </summary>
internal sealed class OverwriteCheck
{
    private const string SubmoduleMode = "160000";
    private const int NamedFiles = 5;

    // A merge has at least this limit, unless a setting changes it.
    private const int RenameLimit = 1000;

    private readonly GitRunner _runner;
    private readonly IgnoredCollisionReader _git;

    public OverwriteCheck(GitRunner runner)
    {
        _runner = runner;
        _git = new IgnoredCollisionReader(runner);
    }

    public async Task ForMergeAsync(string repoPath, string revision, CancellationToken cancellationToken)
    {
        if (await ResolveAsync(repoPath, revision, cancellationToken).ConfigureAwait(false) is not { } commit)
        {
            return;
        }

        if (await ResolveAsync(repoPath, "HEAD", cancellationToken).ConfigureAwait(false) is null)
        {
            await ThrowIfLostAsync(
                repoPath,
                await ReadMissingInIndexAsync(repoPath, commit, cancellationToken).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        var merged = await _runner.RunAsync(
            repoPath,
            ["merge-base", "--all", "HEAD", commit],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // A file that the other side did not change since the base stays deleted here, so the merge does not write it.
        var written = new List<WrittenPath>();
        var bases = merged.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var mergeBase in bases)
        {
            written.AddRange(await ReadWrittenAsync(repoPath, ["diff-tree", "-r", mergeBase, commit], cancellationToken).ConfigureAwait(false));
        }

        await ThrowIfLostAsync(repoPath, written, bases.Length == 1 ? bases[0] : null, cancellationToken).ConfigureAwait(false);
    }

    /// <param name="forkPoint">The rebase starts after this commit. Null: it takes the commits that the new base does not have.</param>
    public async Task ForRebaseAsync(string repoPath, string revision, string? forkPoint, CancellationToken cancellationToken)
    {
        if (await ResolveAsync(repoPath, "HEAD", cancellationToken).ConfigureAwait(false) is null
            || await ResolveAsync(repoPath, revision, cancellationToken).ConfigureAwait(false) is not { } onto)
        {
            return;
        }

        // git leaves a linear branch that already contains the new base as it is.
        if (forkPoint is null
            && !await HasCommitAsync(repoPath, [$"HEAD..{onto}"], cancellationToken).ConfigureAwait(false)
            && !await HasCommitAsync(repoPath, ["--merges", $"{onto}..HEAD"], cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        // git leaves out the commits that the new base has as a copy.
        string[] range = forkPoint is null ? ["--cherry-pick", "--right-only", $"{onto}...HEAD"] : [$"{forkPoint}..HEAD"];
        if (!await KeepsMergesAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            range = ["--no-merges", .. range];
        }

        await ThrowIfReplayLosesAsync(repoPath, onto, range, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>For a rebase in place that starts before <paramref name="sha"/>.</summary>
    public Task ForHistoryEditAsync(string repoPath, string sha, bool isRoot, CancellationToken cancellationToken) =>
        ThrowIfReplayLosesAsync(repoPath, isRoot ? null : $"{sha}^", [isRoot ? "HEAD" : $"{sha}^..HEAD"], cancellationToken);

    public Task ForCherryPickAsync(string repoPath, string sha, CancellationToken cancellationToken) =>
        ForCommitAsync(repoPath, sha, [], cancellationToken);

    public Task ForRevertAsync(string repoPath, string sha, CancellationToken cancellationToken) =>
        ForCommitAsync(repoPath, sha, ["-R"], cancellationToken);

    public async Task ForStashAsync(string repoPath, string stashRef, CancellationToken cancellationToken)
    {
        // git itself refuses to write over a file with the untracked part of a stash, also when it is ignored.
        if (await ResolveAsync(repoPath, stashRef, cancellationToken).ConfigureAwait(false) is { } stash)
        {
            await ThrowIfLostAsync(
                repoPath,
                await ReadWrittenAsync(repoPath, ["diff-tree", "-r", $"{stash}^1", stash], cancellationToken).ConfigureAwait(false),
                $"{stash}^1",
                cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task ForAbortAsync(string repoPath, RepoState state, CancellationToken cancellationToken)
    {
        if (state == RepoState.ApplyingPatches && !await AmAbortRewindsAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        // The commit that the abort goes back to. Without such a file it is HEAD.
        string[] names = state switch
        {
            RepoState.Rebasing => ["rebase-merge/orig-head", "rebase-apply/orig-head"],
            RepoState.CherryPicking or RepoState.Reverting => ["sequencer/head"],
            _ => [],
        };
        // ORIG_HEAD is a ref, and not every ref format keeps it in a file.
        var target = state == RepoState.ApplyingPatches ? "ORIG_HEAD" : "HEAD";
        foreach (var name in names)
        {
            var path = await ReadGitPathAsync(repoPath, name, cancellationToken).ConfigureAwait(false);
            if (File.Exists(path))
            {
                target = (await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)).Trim();
                break;
            }
        }

        if (await ResolveAsync(repoPath, target, cancellationToken).ConfigureAwait(false) is { } commit)
        {
            var written = await ReadMissingInIndexAsync(repoPath, commit, cancellationToken).ConfigureAwait(false);
            if (state == RepoState.Rebasing)
            {
                written.AddRange(await ReadAutostashAsync(repoPath, cancellationToken).ConfigureAwait(false));
            }
            else if (state == RepoState.ApplyingPatches)
            {
                // "git am --abort" first resets to HEAD, then goes back to ORIG_HEAD.
                written.AddRange(await ReadMissingInIndexAsync(repoPath, "HEAD", cancellationToken).ConfigureAwait(false));
            }

            await ThrowIfLostAsync(repoPath, written, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task ForSkipAsync(string repoPath, RepoState state, CancellationToken cancellationToken)
    {
        // The skip first goes back to HEAD, so it writes the files that the stopped commit deleted.
        // A "git am" can run on a branch with no commits.
        var written = await ResolveAsync(repoPath, "HEAD", cancellationToken).ConfigureAwait(false) is null
            ? []
            : await ReadMissingInIndexAsync(repoPath, "HEAD", cancellationToken).ConfigureAwait(false);
        if (state == RepoState.Rebasing)
        {
            written.AddRange(await ReadWrittenByRestOfRebaseAsync(repoPath, cancellationToken).ConfigureAwait(false));
        }
        else if (state == RepoState.ApplyingPatches)
        {
            written.AddRange(await ReadWrittenByRestOfAmAsync(repoPath, cancellationToken).ConfigureAwait(false));
        }

        await ThrowIfLostAsync(repoPath, written, cancellationToken).ConfigureAwait(false);
    }

    public async Task ForRebaseContinueAsync(string repoPath, CancellationToken cancellationToken) =>
        await ThrowIfLostAsync(
            repoPath,
            await ReadWrittenByRestOfRebaseAsync(repoPath, cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

    public async Task ForAmContinueAsync(string repoPath, CancellationToken cancellationToken) =>
        await ThrowIfLostAsync(
            repoPath,
            await ReadWrittenByRestOfAmAsync(repoPath, cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

    // With "--3way" git writes over an ignored file. The patches are mails, and their commits need not exist here.
    private async Task<List<WrittenPath>> ReadWrittenByRestOfAmAsync(string repoPath, CancellationToken cancellationToken) =>
        await new AmPatchReader(_runner)
            .ReadRestAsync(repoPath, await ReadGitPathAsync(repoPath, "rebase-apply", cancellationToken).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false);

    // "git am --abort" goes back only when HEAD is still where the am left it. Otherwise it only ends the am.
    private async Task<bool> AmAbortRewindsAsync(string repoPath, CancellationToken cancellationToken)
    {
        var folder = await ReadGitPathAsync(repoPath, "rebase-apply", cancellationToken).ConfigureAwait(false);
        var safety = Path.Combine(folder, "abort-safety");
        var expected = File.Exists(safety) ? (await File.ReadAllTextAsync(safety, cancellationToken).ConfigureAwait(false)).Trim() : string.Empty;
        return !File.Exists(Path.Combine(folder, "dirtyindex"))
            && expected == (await ResolveAsync(repoPath, "HEAD", cancellationToken).ConfigureAwait(false) ?? string.Empty);
    }

    private async Task<List<WrittenPath>> ReadWrittenByRestOfRebaseAsync(string repoPath, CancellationToken cancellationToken)
    {
        var written = await ReadAutostashAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var (commits, resets) = await ReadRestOfRebaseAsync(repoPath, cancellationToken).ConfigureAwait(false);
        foreach (var label in resets)
        {
            // A label that does not exist yet is a commit that the rest of the rebase makes, so its files are in the commits.
            var commit = await ResolveAsync(repoPath, $"refs/rewritten/{label}", cancellationToken).ConfigureAwait(false)
                ?? await ResolveAsync(repoPath, label, cancellationToken).ConfigureAwait(false);
            if (commit is not null)
            {
                written.AddRange(await ReadMissingInIndexAsync(repoPath, commit, cancellationToken).ConfigureAwait(false));
            }
        }

        if (commits.Count > 0)
        {
            written.AddRange(await ReadWrittenByCommitsAsync(
                repoPath, ["--stdin", "--no-walk"], string.Concat(commits.Select(commit => commit + "\n")), cancellationToken).ConfigureAwait(false));
        }

        return written;
    }

    private async Task<(List<string> Commits, List<string> Resets)> ReadRestOfRebaseAsync(string repoPath, CancellationToken cancellationToken)
    {
        var commits = new List<string>();
        var resets = new List<string>();
        var todo = await ReadGitPathAsync(repoPath, "rebase-merge/git-rebase-todo", cancellationToken).ConfigureAwait(false);
        if (File.Exists(todo))
        {
            foreach (var line in await File.ReadAllLinesAsync(todo, cancellationToken).ConfigureAwait(false))
            {
                switch (line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    case ["fixup" or "f" or "merge" or "m", "-C" or "-c", var commit, ..]:
                        commits.Add(commit);
                        break;
                    case ["pick" or "p" or "reword" or "r" or "edit" or "e" or "squash" or "s" or "fixup" or "f", var commit, ..]:
                        commits.Add(commit);
                        break;
                    case ["reset" or "t", var label, ..]:
                        resets.Add(label);
                        break;
                }
            }
        }

        // "git rebase --apply" has one patch file for each commit. It starts with "From <sha>".
        var patches = await ReadGitPathAsync(repoPath, "rebase-apply", cancellationToken).ConfigureAwait(false);
        if (File.Exists(Path.Combine(patches, "last")))
        {
            var current = await ReadNumberAsync(Path.Combine(patches, "next"), cancellationToken).ConfigureAwait(false);
            var last = await ReadNumberAsync(Path.Combine(patches, "last"), cancellationToken).ConfigureAwait(false);
            for (var number = current + 1; number <= last; number++)
            {
                using var reader = new StreamReader(Path.Combine(patches, number.ToString("D4", CultureInfo.InvariantCulture)));
                if ((await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false))?.Split(' ') is ["From", var commit, ..])
                {
                    commits.Add(commit);
                }
            }
        }

        return (commits, resets);
    }

    private static async Task<int> ReadNumberAsync(string path, CancellationToken cancellationToken) =>
        int.Parse(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);

    // git applies this stash when the rebase ends, also after an abort.
    private async Task<List<WrittenPath>> ReadAutostashAsync(string repoPath, CancellationToken cancellationToken)
    {
        foreach (var name in new[] { "rebase-merge/autostash", "rebase-apply/autostash" })
        {
            var path = await ReadGitPathAsync(repoPath, name, cancellationToken).ConfigureAwait(false);
            if (File.Exists(path))
            {
                var stash = (await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)).Trim();
                return await ReadWrittenAsync(repoPath, ["diff-tree", "-r", $"{stash}^1", stash], cancellationToken).ConfigureAwait(false);
            }
        }

        return [];
    }

    private async Task ForCommitAsync(string repoPath, string sha, string[] options, CancellationToken cancellationToken)
    {
        if (await ResolveAsync(repoPath, sha, cancellationToken).ConfigureAwait(false) is { } commit)
        {
            await ThrowIfLostAsync(
                repoPath,
                await ReadWrittenAsync(repoPath, ["diff-tree", "--root", "--no-commit-id", "-r", .. options, commit], cancellationToken)
                    .ConfigureAwait(false),
                options.Length == 0 ? $"{commit}^" : commit,
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The paths that the new side of the diff has and the old side does not have in this form.</summary>
    private async Task<List<WrittenPath>> ReadWrittenAsync(
        string repoPath,
        string[] diff,
        CancellationToken cancellationToken) =>
        (await _git.ReadRawDiffAsync(repoPath, [.. diff, "--no-renames", "--diff-filter=AMT", "-z", "--"], cancellationToken)
            .ConfigureAwait(false))
        .Select(entry => new WrittenPath(entry.Path, entry.NewMode == SubmoduleMode, entry.Status))
        .ToList();

    private async Task<List<WrittenPath>> ReadMissingInIndexAsync(
        string repoPath,
        string commit,
        CancellationToken cancellationToken) =>
        (await _git.ReadRawDiffAsync(
            repoPath, ["diff-index", "--cached", "--no-renames", "--diff-filter=D", "-z", commit, "--"], cancellationToken)
            .ConfigureAwait(false))
        .Select(entry => new WrittenPath(entry.Path, entry.OldMode == SubmoduleMode, 'A'))
        .ToList();

    private async Task<List<WrittenPath>> ReadWrittenByCommitsAsync(
        string repoPath,
        string[] range,
        string? standardInput,
        CancellationToken cancellationToken) =>
        (await _git.ReadRawDiffAsync(
            repoPath,
            ["-c", "log.showRoot=true", "log", .. range, "--no-show-signature", "--format=", "--raw", "--diff-merges=separate", "--no-renames", "--diff-filter=AMT", "-z", "--"],
            standardInput,
            cancellationToken).ConfigureAwait(false))
        .Select(entry => new WrittenPath(entry.Path, entry.NewMode == SubmoduleMode, entry.Status))
        .ToList();

    // A replay checks out its base, then writes what each commit adds or changes.
    private async Task ThrowIfReplayLosesAsync(string repoPath, string? onto, string[] range, CancellationToken cancellationToken)
    {
        var written = await ReadWrittenByCommitsAsync(repoPath, range, standardInput: null, cancellationToken).ConfigureAwait(false);
        if (onto is not null)
        {
            written.AddRange(await ReadMissingInIndexAsync(repoPath, onto, cancellationToken).ConfigureAwait(false));
        }

        await ThrowIfLostAsync(repoPath, written, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> KeepsMergesAsync(string repoPath, CancellationToken cancellationToken)
    {
        var settings = await ReadSettingsAsync(repoPath, @"^rebase\.rebasemerges$", cancellationToken).ConfigureAwait(false);
        return settings.Count > 0 && !IsOff(settings[^1].Value);
    }

    /// <summary>
    /// The files that have another name in the index than in <paramref name="commit"/>. A merge writes their changes to
    /// the new name. Empty when a setting can make git see other renames than this method.
    /// </summary>
    private async Task<HashSet<string>> ReadRenamedAsync(string repoPath, string commit, CancellationToken cancellationToken)
    {
        var settings = await ReadSettingsAsync(
            repoPath, @"^(merge\.renames|diff\.renames|(merge|diff)\.renamelimit|pull\.twohead|branch\..*\.mergeoptions)$", cancellationToken)
            .ConfigureAwait(false);
        foreach (var (key, value) in settings)
        {
            var same = key.EndsWith(".renames", StringComparison.Ordinal) ? !IsOff(value)
                : key.EndsWith(".renamelimit", StringComparison.Ordinal)
                    && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var limit) && limit >= RenameLimit;
            if (!same)
            {
                return [];
            }
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["diff-index", "--cached", "--find-renames", $"-l{RenameLimit}", "--no-rename-empty", "--diff-filter=R", "-z", commit, "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // "<modes, shas and status>" NUL "<old path>" NUL "<new path>" NUL
        return result.StandardOutput.Split('\0').Chunk(3).Where(fields => fields.Length == 3).Select(fields => fields[1])
            .ToHashSet(StringComparer.Ordinal);
    }

    private static bool IsOff(string value) => value.ToLowerInvariant() is "false" or "no" or "off" or "0" or "";

    private async Task<List<(string Key, string Value)>> ReadSettingsAsync(string repoPath, string pattern, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["config", "-z", "--get-regexp", pattern],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // "<key>" LF "<value>" NUL. A key with no "=" has no LF and means true.
        return result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('\n', 2))
            .Select(parts => (parts[0], parts.Length == 2 ? parts[1] : "true"))
            .ToList();
    }

    private Task ThrowIfLostAsync(string repoPath, List<WrittenPath> written, CancellationToken cancellationToken) =>
        ThrowIfLostAsync(repoPath, written, renameBase: null, cancellationToken);

    /// <param name="renameBase">The old side of a merge of changes, or null when the operation does not follow renames.</param>
    private async Task ThrowIfLostAsync(
        string repoPath,
        List<WrittenPath> written,
        string? renameBase,
        CancellationToken cancellationToken)
    {
        if (written.Count == 0)
        {
            return;
        }

        var scan = await new ResetCollisionReader(_runner).ReadPathsAsync(repoPath, written, cancellationToken).ConfigureAwait(false);
        if ((scan.Refusal is not null || scan.Files.Count > 0) && renameBase is not null && written.Any(item => item.Status == 'M'))
        {
            var renamed = await ReadRenamedAsync(repoPath, renameBase, cancellationToken).ConfigureAwait(false);
            if (written.RemoveAll(item => item.Status == 'M' && renamed.Contains(item.Path)) > 0)
            {
                await ThrowIfLostAsync(repoPath, written, cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        if (scan.Refusal is not null)
        {
            throw new InvalidOperationException($"No files were changed. {scan.Refusal}");
        }

        if (scan.Files.Count > 0)
        {
            var more = scan.Files.Count > NamedFiles ? $" and {scan.Files.Count - NamedFiles} more" : string.Empty;
            throw new InvalidOperationException(
                "No files were changed. The operation would overwrite files that are not in git: "
                + $"{string.Join(", ", scan.Files.Take(NamedFiles))}{more}. Move or delete them, then try again.");
        }
    }

    // git reports a bad revision itself, so the check only skips it.
    private async Task<string?> ResolveAsync(string repoPath, string revision, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--verify", "--quiet", "--end-of-options", $"{revision}^{{commit}}"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    private async Task<bool> HasCommitAsync(string repoPath, string[] range, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-list", "--max-count=1", .. range, "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Length > 0;
    }

    private async Task<string> ReadGitPathAsync(string repoPath, string name, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-parse", "--git-path", name],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return Path.GetFullPath(result.StandardOutput.Trim(), repoPath);
    }
}
