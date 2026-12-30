using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Text;

namespace Woodpile.Git.Ops;

/// <summary>Moves the local branches to their upstreams. It never switches a branch.</summary>
public sealed class UpdateAllOps
{
    private const string BranchPrefix = "refs/heads/";

    private readonly GitRunner _runner;

    public UpdateAllOps(GitRunner runner)
    {
        _runner = runner;
    }

    /// <summary>Runs in the tests between the backup and the last check of a branch.</summary>
    internal Action<BranchUpdateStep>? BeforeCheckForTests { get; set; }

    /// <summary>Runs in the tests after the current branch moved.</summary>
    internal Action? BeforeSubmodulesForTests { get; set; }

    public async Task FetchAsync(string repoPath, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        await ThrowIfFetchWritesBranchesAsync(repoPath, cancellationToken).ConfigureAwait(false);
        // Without "--force" the fetch fails on a tag that the remote moved.
        await new RemoteOps(_runner).FetchWithOptionsAsync(
            repoPath,
            new FetchOptions(AllRemotes: true, Prune: true, Tags: true, ForceTags: true),
            onOutput,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Compares each local branch with its upstream. Changes nothing.</summary>
    public async Task<IReadOnlyList<BranchUpdateStep>> BuildPlanAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        var refs = await ReadRefsAsync(repoPath, ["refs/heads", "refs/remotes"], cancellationToken).ConfigureAwait(false);
        var shas = refs.ToDictionary(item => item.Name, item => item.Sha, StringComparer.Ordinal);
        var places = await ReadPlacesAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var plan = new List<BranchUpdateStep>();
        // A symbolic branch is another name of a branch that has its own step.
        foreach (var item in refs.Where(item => item.Name.StartsWith(BranchPrefix, StringComparison.Ordinal) && item.Target.Length == 0))
        {
            var step = await CompareAsync(repoPath, item, shas, cancellationToken).ConfigureAwait(false);
            step = step with { IsCurrent = step.Branch == places.Current };
            plan.Add(step.Moves
                ? step with { Skip = await ReadSkipAsync(repoPath, step, places, cancellationToken).ConfigureAwait(false) }
                : step);
        }

        return plan;
    }

    /// <summary>
    /// Moves the branches of the plan. The user must confirm the steps with <see cref="BranchUpdateStep.NeedsConfirmation"/>
    /// before this call. A failed branch does not stop the others, and a cancel stops between two branches.
    /// </summary>
    public async Task<IReadOnlyList<BranchUpdateResult>> RunAsync(
        string repoPath,
        IReadOnlyList<BranchUpdateStep> plan,
        Action<BranchUpdateResult>? onResult = null,
        CancellationToken cancellationToken = default)
    {
        var results = new List<BranchUpdateResult>();
        foreach (var step in plan)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = step.Moves
                ? await TryMoveAsync(repoPath, step, cancellationToken).ConfigureAwait(false)
                : DescribeUnmoved(step);
            results.Add(result);
            onResult?.Invoke(result);
        }

        return results;
    }

    private static BranchUpdateResult DescribeUnmoved(BranchUpdateStep step) => step switch
    {
        { Skip: { } skip } => new(step, BranchUpdateOutcome.Skipped, skip.Reason, skip.NeedsAttention),
        { Kind: BranchUpdateKind.Diverged } => new(step, BranchUpdateOutcome.Skipped, "the branch has own commits", NeedsAttention: true),
        { Kind: BranchUpdateKind.UpstreamGone } => new(step, BranchUpdateOutcome.Skipped, $"upstream {step.Upstream} is gone"),
        _ => new(step, BranchUpdateOutcome.Unchanged),
    };

    private async Task<BranchUpdateResult> TryMoveAsync(string repoPath, BranchUpdateStep step, CancellationToken cancellationToken)
    {
        try
        {
            return await MoveAsync(repoPath, step, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is GitException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new BranchUpdateResult(step, BranchUpdateOutcome.Failed, ReasonOf(exception), NeedsAttention: true);
        }
    }

    // Only the submodule update can be stopped: a stop inside the move would hide what happened to the branch.
    private async Task<BranchUpdateResult> MoveAsync(string repoPath, BranchUpdateStep step, CancellationToken cancellationToken)
    {
        var rewrite = new RewriteOps(_runner);
        var rebased = step.Kind == BranchUpdateKind.UpstreamRebased;
        var backup = rebased
            ? await rewrite.CreateRefBackupAsync(repoPath, BackupKind.Head, step.OldSha, step.Branch, CancellationToken.None).ConfigureAwait(false)
            : null;

        BeforeCheckForTests?.Invoke(step);
        if (await CheckAgainAsync(repoPath, step).ConfigureAwait(false) is { } stopped)
        {
            if (backup is not null)
            {
                await rewrite.DeleteBackupAsync(repoPath, backup.RefName, backup.Sha, CancellationToken.None).ConfigureAwait(false);
            }

            return stopped;
        }

        // The submodules move later, after the check for commits that no ref has.
        string[] keepSubmodules = ["-c", "submodule.recurse=false"];
        if (!step.IsCurrent)
        {
            await _runner.RunAsync(
                repoPath,
                ["update-ref", "-m", $"woodpile: update all, move to {step.Upstream}", BranchPrefix + step.Branch, step.NewSha, step.OldSha],
                cancellationToken: CancellationToken.None).ConfigureAwait(false);
        }
        else if (rebased)
        {
            await _runner.RunAsync(
                repoPath,
                [.. keepSubmodules, "reset", "--hard", step.NewSha],
                cancellationToken: CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            // The options win over "branch.<name>.mergeOptions" of the user.
            await _runner.RunAsync(
                repoPath,
                [.. keepSubmodules, "merge", "--ff-only", "--no-squash", "--no-autostash", "--no-overwrite-ignore", step.NewSha],
                cancellationToken: CancellationToken.None).ConfigureAwait(false);
        }

        var problem = step.IsCurrent ? await UpdateSubmodulesAsync(repoPath, cancellationToken).ConfigureAwait(false) : null;
        return new BranchUpdateResult(
            step,
            rebased ? BranchUpdateOutcome.Rebased : BranchUpdateOutcome.Updated,
            NeedsAttention: problem is not null,
            SubmoduleProblem: problem);
    }

    /// <returns>Why the branch must not move any more, or null.</returns>
    private async Task<BranchUpdateResult?> CheckAgainAsync(string repoPath, BranchUpdateStep step)
    {
        var tip = (await ReadRefsAsync(repoPath, [BranchPrefix + step.Branch], CancellationToken.None).ConfigureAwait(false))
            .FirstOrDefault(item => item.Name == BranchPrefix + step.Branch);
        if (tip is null || tip.Sha != step.OldSha || tip.Target.Length > 0)
        {
            return new BranchUpdateResult(step, BranchUpdateOutcome.Failed, "the branch changed after the check", NeedsAttention: true);
        }

        var places = await ReadPlacesAsync(repoPath, CancellationToken.None).ConfigureAwait(false);
        if (step.IsCurrent != (step.Branch == places.Current))
        {
            return new BranchUpdateResult(step, BranchUpdateOutcome.Failed, "another branch was checked out after the check", NeedsAttention: true);
        }

        return await ReadSkipAsync(repoPath, step, places, CancellationToken.None).ConfigureAwait(false) is { } skip
            ? new BranchUpdateResult(step, BranchUpdateOutcome.Skipped, skip.Reason, skip.NeedsAttention)
            : null;
    }

    private async Task<BranchUpdateStep> CompareAsync(
        string repoPath,
        RefEntry item,
        Dictionary<string, string> shas,
        CancellationToken cancellationToken)
    {
        BranchUpdateStep Step(BranchUpdateKind kind, string newSha = "", int own = 0) =>
            new(item.Name[BranchPrefix.Length..], item.UpstreamShort, item.Sha, newSha, kind, own);

        if (item.Upstream.Length == 0)
        {
            return Step(BranchUpdateKind.NoUpstream);
        }

        // A refspec of the user can put the upstream outside "refs/remotes".
        if (!shas.TryGetValue(item.Upstream, out var upstream))
        {
            var parsed = await TryReadAsync(
                repoPath,
                ["rev-parse", "--verify", "--quiet", item.Upstream + "^{commit}"],
                cancellationToken).ConfigureAwait(false);
            if (parsed.ExitCode != 0)
            {
                return Step(BranchUpdateKind.UpstreamGone);
            }

            upstream = parsed.StandardOutput.Trim();
        }

        if (upstream == item.Sha)
        {
            return Step(BranchUpdateKind.UpToDate, upstream);
        }

        var counts = (await ReadAsync(repoPath, ["rev-list", "--left-right", "--count", $"{item.Sha}...{upstream}"], cancellationToken).ConfigureAwait(false))
            .StandardOutput.Trim().Split('\t');
        if (counts[0] == "0")
        {
            return Step(BranchUpdateKind.FastForward, upstream);
        }

        if (counts[1] == "0")
        {
            return Step(BranchUpdateKind.Ahead, upstream);
        }

        var cherry = await ReadAsync(repoPath, ["cherry", upstream, item.Sha], cancellationToken).ConfigureAwait(false);
        // "git cherry" leaves out merge commits, and a merge can hold the resolution of a conflict.
        var merges = await ReadAsync(repoPath, ["rev-list", "--count", "--merges", $"{upstream}..{item.Sha}"], cancellationToken).ConfigureAwait(false);
        var own = cherry.StandardOutput.Split('\n').Count(line => line.StartsWith('+'))
            + int.Parse(merges.StandardOutput.Trim(), CultureInfo.InvariantCulture);
        return own == 0
            ? Step(BranchUpdateKind.UpstreamRebased, upstream)
            : Step(BranchUpdateKind.Diverged, upstream, own);
    }

    private async Task<BranchUpdateSkip?> ReadSkipAsync(string repoPath, BranchUpdateStep step, Places places, CancellationToken cancellationToken)
    {
        // The same branch can be checked out in two folders with "--ignore-other-worktrees".
        var folders = places.Worktrees.Where(worktree => worktree.Branch == step.Branch).ToList();
        if (folders.Count > (step.IsCurrent ? 1 : 0))
        {
            var other = folders.FirstOrDefault(worktree => !PathText.Same(worktree.Path, repoPath)) ?? folders[0];
            return new BranchUpdateSkip($"checked out in worktree {other.Path}", NeedsAttention: false);
        }

        // HEAD keeps the name that the user typed, and such a file system finds the same branch for it.
        if (places.IgnoresCase
            && places.Worktrees.Select(worktree => worktree.Branch).Append(places.Current).FirstOrDefault(name =>
                name != step.Branch && string.Equals(name, step.Branch, StringComparison.OrdinalIgnoreCase)) is { } sameName)
        {
            return new BranchUpdateSkip($"checked out as {sameName}, a name that differs only in upper and lower case", NeedsAttention: true);
        }

        if (places.Busy.Contains(step.Branch))
        {
            return new BranchUpdateSkip("a rebase or a bisect uses the branch", NeedsAttention: true);
        }

        if (!step.IsCurrent)
        {
            return null;
        }

        if (await new RewriteOps(_runner).ReadRestoreBlockedReasonAsync(repoPath, cancellationToken).ConfigureAwait(false) is not null)
        {
            return new BranchUpdateSkip("a merge, rebase, cherry-pick or revert is not finished", NeedsAttention: true);
        }

        // Untracked files stay out: only those in the way matter, and the scan below finds them.
        var status = await ReadAsync(
            repoPath,
            ["status", "--porcelain=v2", "-z", "--no-show-stash", "--untracked-files=no", "--ignore-submodules=untracked"],
            cancellationToken).ConfigureAwait(false);
        if (status.StandardOutput.Length > 0)
        {
            return new BranchUpdateSkip("working tree is not clean", NeedsAttention: true);
        }

        if (await ReadHiddenFileAsync(repoPath, step, cancellationToken).ConfigureAwait(false) is { } hidden)
        {
            return new BranchUpdateSkip($"git does not show changes in {hidden} (assume-unchanged or skip-worktree)", NeedsAttention: true);
        }

        return await ReadCollisionAsync(repoPath, step.NewSha, "", cancellationToken).ConfigureAwait(false) is { } collision
            ? new BranchUpdateSkip(collision, NeedsAttention: true)
            : null;
    }

    /// <param name="prefix">The path of the folder in the repository of the user, with a slash at the end, or empty.</param>
    /// <returns>Which files outside git a move to the commit overwrites, or null.</returns>
    private async Task<string?> ReadCollisionAsync(string folder, string commit, string prefix, CancellationToken cancellationToken)
    {
        var scan = await new ResetCollisionReader(_runner).ReadAsync(folder, commit, cancellationToken).ConfigureAwait(false);
        if (scan.Refusal is not null)
        {
            return prefix + scan.Refusal;
        }

        return scan.Files.Count == 0
            ? null
            : $"the update would overwrite {prefix}{scan.Files[0]}{(scan.Files.Count > 1 ? $" and {scan.Files.Count - 1} more" : "")}, not in git";
    }

    /// <summary>A file that the move writes and whose edits "git status" does not show. git overwrites such edits.</summary>
    private async Task<string?> ReadHiddenFileAsync(string repoPath, BranchUpdateStep step, CancellationToken cancellationToken)
    {
        var files = await ReadAsync(repoPath, ["ls-files", "-v", "-z"], cancellationToken).ConfigureAwait(false);
        // "S" is skip-worktree, and a small letter is assume-unchanged. A sparse checkout has no file on disk.
        var hidden = files.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(entry => entry[0] == 'S' || char.IsAsciiLetterLower(entry[0]))
            .Select(entry => entry[2..])
            .Where(path => File.Exists(Path.Combine(repoPath, path)))
            .ToHashSet(StringComparer.Ordinal);
        if (hidden.Count == 0)
        {
            return null;
        }

        var written = await ReadAsync(
            repoPath,
            ["diff-tree", "-r", "-z", "--name-only", "--no-renames", step.OldSha, step.NewSha],
            cancellationToken).ConfigureAwait(false);
        return written.StandardOutput.Split('\0').FirstOrDefault(hidden.Contains);
    }

    /// <returns>Why the submodules did not move, or null.</returns>
    private async Task<string?> UpdateSubmodulesAsync(string repoPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(Path.Combine(repoPath, ".gitmodules")))
        {
            return null;
        }

        BeforeSubmodulesForTests?.Invoke();
        try
        {
            var submodules = new SubmoduleOps(_runner);
            var lost = await submodules.ReadLostHeadsAsync(repoPath, cancellationToken).ConfigureAwait(false);
            if (lost.Count > 0)
            {
                return $"{lost[0].Path} is on a commit that no branch or tag has";
            }

            var moves = new List<SubmoduleMove>();
            if (await PlanSubmodulesAsync(repoPath, "HEAD", "", moves, cancellationToken).ConfigureAwait(false) is { } collision)
            {
                return collision;
            }

            // Only the submodules that the check saw. A parent comes before its nested submodules.
            foreach (var move in moves)
            {
                await submodules.UpdateOneAsync(move.Parent, move.Path, cancellationToken).ConfigureAwait(false);
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            return "stopped";
        }
        catch (Exception exception) when (exception is GitException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return ReasonOf(exception);
        }
    }

    /// <summary>Finds the submodules on disk, also nested ones, that are not on the commit that their parent wants.</summary>
    /// <returns>Why the submodules must not move, or null.</returns>
    private async Task<string?> PlanSubmodulesAsync(
        string parent,
        string parentCommit,
        string prefix,
        List<SubmoduleMove> moves,
        CancellationToken cancellationToken)
    {
        var tree = await ReadAsync(parent, ["ls-tree", "-r", "-z", parentCommit], cancellationToken).ConfigureAwait(false);
        // "160000 commit sha<tab>path"
        foreach (var entry in tree.StandardOutput.Split('\0').Where(entry => entry.StartsWith("160000 ", StringComparison.Ordinal)))
        {
            var tab = entry.IndexOf('\t');
            var target = entry[..tab].Split(' ')[2];
            var path = entry[(tab + 1)..];
            var folder = Path.GetFullPath(path, parent);
            if (!Path.Exists(Path.Combine(folder, ".git")))
            {
                continue;
            }

            var head = (await ReadAsync(folder, ["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false)).StandardOutput.Trim();
            if (head != target)
            {
                if (!await HasCommitAsync(folder, target, cancellationToken).ConfigureAwait(false))
                {
                    await _runner.RunAsync(folder, ["fetch", "--quiet"], cancellationToken: cancellationToken).ConfigureAwait(false);
                    if (!await HasCommitAsync(folder, target, cancellationToken).ConfigureAwait(false))
                    {
                        return $"the remote of {prefix}{path} does not have commit {target[..7]}";
                    }
                }

                if (await ReadCollisionAsync(folder, target, $"{prefix}{path}/", cancellationToken).ConfigureAwait(false) is { } collision)
                {
                    return collision;
                }

                moves.Add(new SubmoduleMove(parent, path));
            }

            if (await PlanSubmodulesAsync(folder, target, $"{prefix}{path}/", moves, cancellationToken).ConfigureAwait(false) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private async Task<bool> HasCommitAsync(string folder, string sha, CancellationToken cancellationToken) =>
        (await TryReadAsync(folder, ["rev-parse", "--verify", "--quiet", sha + "^{commit}"], cancellationToken).ConfigureAwait(false)).ExitCode == 0;

    // A mirror refspec such as "+refs/*:refs/*" would move or prune local branches before the user sees the plan.
    private async Task ThrowIfFetchWritesBranchesAsync(string repoPath, CancellationToken cancellationToken)
    {
        var config = await TryReadAsync(
            repoPath,
            ["config", "-z", "--get-regexp", @"^remote\..*\.fetch$"],
            cancellationToken).ConfigureAwait(false);
        foreach (var entry in config.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var refspec = entry[(entry.IndexOf('\n') + 1)..];
            var colon = refspec.IndexOf(':');
            if (colon >= 0 && WritesBranches(refspec[(colon + 1)..]))
            {
                throw new InvalidOperationException(
                    $"Nothing was updated. The fetch setting \"{refspec}\" of a remote writes into local branches.");
            }
        }
    }

    private static bool WritesBranches(string target)
    {
        var star = target.IndexOf('*');
        var start = star < 0 ? target : target[..star];
        return target.Length > 0
            && (!target.StartsWith("refs/", StringComparison.Ordinal)
                || start.StartsWith(BranchPrefix, StringComparison.Ordinal)
                || (star >= 0 && BranchPrefix.StartsWith(start, StringComparison.Ordinal)));
    }

    private async Task<Places> ReadPlacesAsync(string repoPath, CancellationToken cancellationToken)
    {
        var head = await TryReadAsync(repoPath, ["symbolic-ref", "--quiet", "HEAD"], cancellationToken).ConfigureAwait(false);
        var current = head.StandardOutput.Trim();
        var ignoreCase = await TryReadAsync(repoPath, ["config", "--type=bool", "--get", "core.ignorecase"], cancellationToken).ConfigureAwait(false);
        var ignoresCase = OperatingSystem.IsWindows() || ignoreCase.StandardOutput.Trim() == "true";
        return new Places(
            current.StartsWith(BranchPrefix, StringComparison.Ordinal) ? current[BranchPrefix.Length..] : null,
            await new WorktreeOps(_runner).ListAsync(repoPath, cancellationToken).ConfigureAwait(false),
            await ReadBusyBranchesAsync(repoPath, ignoresCase, cancellationToken).ConfigureAwait(false),
            ignoresCase);
    }

    // During a rebase or a bisect HEAD is detached, so the worktree list does not name the branch.
    private async Task<HashSet<string>> ReadBusyBranchesAsync(string repoPath, bool ignoresCase, CancellationToken cancellationToken)
    {
        var common = Path.GetFullPath(
            (await ReadAsync(repoPath, ["rev-parse", "--git-common-dir"], cancellationToken).ConfigureAwait(false)).StandardOutput.Trim(),
            repoPath);
        var worktrees = Path.Combine(common, "worktrees");
        string[] folders = [common, .. Directory.Exists(worktrees) ? Directory.GetDirectories(worktrees) : []];
        string[] names =
        [
            Path.Combine("rebase-merge", "head-name"),
            Path.Combine("rebase-merge", "update-refs"),
            Path.Combine("rebase-apply", "head-name"),
            "BISECT_START",
        ];
        var busy = new HashSet<string>(ignoresCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var file in folders.SelectMany(folder => names.Select(name => Path.Combine(folder, name))).Where(File.Exists))
        {
            foreach (var line in await File.ReadAllLinesAsync(file, cancellationToken).ConfigureAwait(false))
            {
                // "BISECT_START" has the short name.
                busy.Add(line.StartsWith(BranchPrefix, StringComparison.Ordinal) ? line[BranchPrefix.Length..] : line);
            }
        }

        return busy;
    }

    private async Task<IReadOnlyList<RefEntry>> ReadRefsAsync(string repoPath, string[] patterns, CancellationToken cancellationToken)
    {
        var result = await ReadAsync(
            repoPath,
            [
                "for-each-ref",
                "--format=%(refname)%00%(objectname)%00%(symref)%00%(upstream)%00%(upstream:short)",
                .. patterns,
            ],
            cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r').Split('\0'))
            .Select(fields => new RefEntry(fields[0], fields[1], fields[2], fields[3], fields[4]))
            .ToList();
    }

    private Task<GitResult> ReadAsync(string repoPath, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _runner.RunAsync(repoPath, arguments, new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken);

    /// <summary>For a command with exit code 1 when it finds nothing.</summary>
    private Task<GitResult> TryReadAsync(string repoPath, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken);

    private static string ReasonOf(Exception exception)
    {
        var text = exception is GitException { StandardError.Length: > 0 } git ? git.StandardError : exception.Message;
        return string.Join(' ', text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <param name="Target">The ref that a symbolic ref points to, or empty.</param>
    private sealed record RefEntry(string Name, string Sha, string Target, string Upstream, string UpstreamShort);

    /// <param name="Current">The branch of HEAD in the folder of the command, or null.</param>
    /// <param name="Busy">The branches that a rebase or a bisect moves or returns to.</param>
    private sealed record Places(string? Current, IReadOnlyList<WorktreeInfo> Worktrees, HashSet<string> Busy, bool IgnoresCase);

    private sealed record SubmoduleMove(string Parent, string Path);
}
