using System.Globalization;
using System.Text;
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
    private const int MaxSequencerTodoBytes = 256 * 1024;
    private const int MaxSequencerSteps = 512;
    private const int MaxRelocationWork = 100_000;
    private const int MaxRenameEvidenceChecks = 128;
    private const int MaxCandidateBytes = 8 * 1024 * 1024;
    private static readonly TimeSpan PairTimeout = TimeSpan.FromSeconds(30);

    // A merge has at least this limit, unless a setting changes it.
    private const int DefaultRenameLimit = 1000;
    private const string DefaultRenameOption = "--find-renames";

    private readonly GitRunner _runner;
    private readonly IgnoredCollisionReader _git;

    private static readonly RenameSelection DefaultRenames = new(DefaultRenameOption, Override: false, Enabled: true);

    private readonly record struct RenameSelection(string Option, bool Override, bool Enabled);

    private readonly record struct RenameRules(string Option, int Limit, bool Enabled);

    private readonly record struct PairChange(string NewMode, char Status, string Path, string? NewPath);

    private sealed class ReplayStep(string commit, string parent)
    {
        public string Commit { get; } = commit;

        public string Parent { get; } = parent;

        public List<WrittenPath> Changes { get; } = [];

        public bool AddsInFolder => Changes.Any(item => item.Status == 'A' && item.Path.Contains('/'));

        /// <summary>The folders that this commit renames.</summary>
        public List<(string Source, string Destination)> Renames { get; set; } = [];

        /// <summary>The folders that the commits before this one rename and that its parent has.</summary>
        public List<(string Source, string Destination)> EarlierRenames { get; set; } = [];

        /// <summary>The folders that the new base renames.</summary>
        public List<(string Source, string Destination)> OntoRenames { get; set; } = [];

        /// <summary>The files of the new base at the place where the renames of this commit put them.</summary>
        public List<WrittenPath> RelocatedFromOnto { get; set; } = [];
    }

    public OverwriteCheck(GitRunner runner)
    {
        _runner = runner;
        _git = new IgnoredCollisionReader(runner);
    }

    /// <summary>"git switch" itself refuses for other files, so only the submodule folders need a check.</summary>
    public async Task ForSwitchAsync(string repoPath, string revision, CancellationToken cancellationToken)
    {
        // For "git switch" a branch wins over a tag with the same name.
        if ((await ResolveAsync(repoPath, $"refs/heads/{revision}", cancellationToken).ConfigureAwait(false)
            ?? await ResolveAsync(repoPath, revision, cancellationToken).ConfigureAwait(false)) is { } commit)
        {
            var lost = await new SubmoduleFolderReader(_runner).ReadLostAsync(repoPath, commit, cancellationToken).ConfigureAwait(false);
            ThrowIfAny(lost.Select(path => path + "/").ToList());
        }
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
        var rules = await ReadRenameRulesAsync(repoPath, await ReadMergeRenameOptionsAsync(repoPath, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        var autostash = await MergeAutostashEnabledAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var written = new List<WrittenPath>();
        var renamePairs = new List<(string Source, string Destination)>();
        var bases = merged.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var mergeBase in bases)
        {
            var changes = await ReadWrittenAsync(repoPath, ["diff-tree", "-r", mergeBase, commit], cancellationToken).ConfigureAwait(false);
            if (rules.Enabled)
            {
                await AddRelocatedAsync(repoPath, changes, mergeBase, index: true, rules, "HEAD", cancellationToken).ConfigureAwait(false);
                await AddReverseRelocatedAsync(repoPath, changes, mergeBase, commit, rules, cancellationToken).ConfigureAwait(false);
                if (autostash)
                {
                    renamePairs.AddRange(await ReadDirectoryRenamesAsync(
                        repoPath, ["diff-tree", "-r", mergeBase, commit], rules, cancellationToken).ConfigureAwait(false));
                }
            }
            written.AddRange(changes);
        }

        if (autostash)
        {
            await AddAutostashRisksAsync(repoPath, written, renamePairs, cancellationToken).ConfigureAwait(false);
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

        await ThrowIfReplayLosesAsync(repoPath, onto, range, await AutostashEnabledAsync(repoPath, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>For a rebase in place that starts before <paramref name="sha"/>.</summary>
    public async Task ForHistoryEditAsync(string repoPath, string sha, bool isRoot, CancellationToken cancellationToken)
    {
        // "diff-tree --stdin" needs the full id. It reads "<sha>^" as <sha>, without an error.
        var onto = isRoot
            ? null
            : (await _runner.RunAsync(
                repoPath, ["rev-parse", "--verify", $"{sha}^"], new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken).ConfigureAwait(false))
                .StandardOutput.Trim();
        await ThrowIfReplayLosesAsync(repoPath, onto, [isRoot ? "HEAD" : $"{onto}..HEAD"], autostash: true, cancellationToken).ConfigureAwait(false);
    }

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

    public async Task ForMergeAutostashAsync(string repoPath, bool abort, CancellationToken cancellationToken)
    {
        if (await ResolveAsync(repoPath, "MERGE_AUTOSTASH", cancellationToken).ConfigureAwait(false) is { } stash)
        {
            var baseCommit = $"{stash}^1";
            var changes = await ReadWrittenAsync(repoPath, ["diff-tree", "-r", baseCommit, stash], cancellationToken).ConfigureAwait(false);
            var branchRules = await ReadRenameRulesAsync(
                repoPath, await ReadMergeRenameOptionsAsync(repoPath, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            var configRules = await ReadRenameRulesAsync(repoPath, DefaultRenames, cancellationToken).ConfigureAwait(false);
            var rules = CombineRenameRules(branchRules, configRules);
            await AddRelocatedAsync(repoPath, changes, baseCommit, !abort, rules, abort ? "ORIG_HEAD" : "HEAD", cancellationToken).ConfigureAwait(false);
            if (!abort)
            {
                await AddReverseRelocatedAsync(repoPath, changes, baseCommit, stash, rules, cancellationToken).ConfigureAwait(false);
            }
            await ThrowIfLostAsync(repoPath, changes, baseCommit, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <returns>The commit that an abort goes back to, or null when it moves nothing.</returns>
    public async Task<string?> ReadAbortTargetAsync(string repoPath, RepoState state, CancellationToken cancellationToken)
    {
        if (state == RepoState.ApplyingPatches && !await AmAbortRewindsAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        // Without such a file it is HEAD.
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

        return await ResolveAsync(repoPath, target, cancellationToken).ConfigureAwait(false);
    }

    public async Task ForAbortAsync(string repoPath, RepoState state, CancellationToken cancellationToken)
    {
        if (await ReadAbortTargetAsync(repoPath, state, cancellationToken).ConfigureAwait(false) is { } commit)
        {
            var written = await ReadMissingInIndexAsync(repoPath, commit, cancellationToken).ConfigureAwait(false);
            if (state == RepoState.Rebasing)
            {
                var rules = await ReadRenameRulesAsync(
                    repoPath, await ReadRebaseRenameOptionsAsync(repoPath, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
                written.AddRange(await ReadAutostashAsync(repoPath, rules, cancellationToken).ConfigureAwait(false));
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
            written.AddRange(await ReadWrittenByRestOfRebaseAsync(repoPath, skip: true, cancellationToken).ConfigureAwait(false));
        }
        else if (state == RepoState.ApplyingPatches)
        {
            written.AddRange(await ReadWrittenByRestOfAmAsync(repoPath, cancellationToken).ConfigureAwait(false));
        }

        await ThrowIfLostAsync(repoPath, written, cancellationToken).ConfigureAwait(false);
        if (state is RepoState.CherryPicking or RepoState.Reverting)
        {
            await ForSequencerContinueAsync(repoPath, state, skip: true, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task ForRebaseContinueAsync(string repoPath, CancellationToken cancellationToken) =>
        await ThrowIfLostAsync(
            repoPath,
            await ReadWrittenByRestOfRebaseAsync(repoPath, skip: false, cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

    public async Task ForAmContinueAsync(string repoPath, CancellationToken cancellationToken) =>
        await ThrowIfLostAsync(
            repoPath,
            await ReadWrittenByRestOfAmAsync(repoPath, cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

    public Task ForSequencerContinueAsync(string repoPath, RepoState state, CancellationToken cancellationToken) =>
        ForSequencerContinueAsync(repoPath, state, skip: false, cancellationToken);

    private async Task ForSequencerContinueAsync(string repoPath, RepoState state, bool skip, CancellationToken cancellationToken)
    {
        var todo = await ReadGitPathAsync(repoPath, "sequencer/todo", cancellationToken).ConfigureAwait(false);
        if (!File.Exists(todo))
        {
            if (Directory.Exists(Path.GetDirectoryName(todo)))
            {
                await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        var data = new byte[MaxSequencerTodoBytes + 1];
        await using var stream = new FileStream(todo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
        var length = 0;
        while (length < data.Length)
        {
            var count = await stream.ReadAsync(data.AsMemory(length), cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                break;
            }

            length += count;
        }

        if (length > MaxSequencerTodoBytes || Array.IndexOf(data, (byte)0, 0, length) >= 0)
        {
            await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
            return;
        }

        var lines = Encoding.UTF8.GetString(data, 0, length).Split('\n')
            .Where(line => !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#'))
            .Select(line => line.TrimEnd('\r'))
            .ToArray();
        if (lines.Length > MaxSequencerSteps)
        {
            await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
            return;
        }

        var expected = state == RepoState.CherryPicking ? "pick" : "revert";
        var currentRef = state == RepoState.CherryPicking ? "CHERRY_PICK_HEAD" : "REVERT_HEAD";
        var current = await ResolveAsync(repoPath, currentRef, cancellationToken).ConfigureAwait(false);
        var opts = await ReadGitPathAsync(repoPath, "sequencer/opts", cancellationToken).ConfigureAwait(false);
        var mainline = 1;
        var hasMainline = false;
        var selection = DefaultRenames;
        if (File.Exists(opts))
        {
            var config = await _runner.RunAsync(
                repoPath, ["config", "--file", opts, "--get", "options.mainline"],
                new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (config.ExitCode > 1 || (config.ExitCode == 0 && (!int.TryParse(config.StandardOutput.Trim(), out mainline) || mainline < 1)))
            {
                await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                return;
            }

            hasMainline = config.ExitCode == 0;
            var strategyName = await _runner.RunAsync(
                repoPath, ["config", "--file", opts, "--get", "options.strategy"],
                new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (strategyName.ExitCode > 1 || (strategyName.ExitCode == 0 && strategyName.StandardOutput.Trim() is not ("ort" or "recursive")))
            {
                await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                return;
            }

            var strategy = await _runner.RunAsync(
                repoPath, ["config", "--file", opts, "--get-all", "options.strategy-option"],
                new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (strategy.ExitCode > 1)
            {
                await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                return;
            }

            var optionParts = new List<string>();
            foreach (var raw in strategy.StandardOutput.Split('\n'))
            {
                var value = raw.TrimEnd('\r');
                if (value.Length == 0)
                {
                    continue;
                }

                if (!TrySplitRenameOptions(value, out var tokens) || tokens.Count != 1)
                {
                    await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                optionParts.Add(tokens[0]);
            }

            selection = await ParseRenameOptionsListAsync(repoPath, optionParts, allowMergeOptions: false, cancellationToken).ConfigureAwait(false);
        }

        var rules = await ReadRenameRulesAsync(repoPath, selection, cancellationToken).ConfigureAwait(false);
        var steps = new List<List<WrittenPath>>();
        var stepAdditions = new List<List<string>>();
        var stepRenames = new List<List<(string Source, string Destination)>>();
        var stepTrees = new List<(string? Before, string? After)>();
        var deleted = new List<(string Path, int Step)>();
        long candidateCount = 0;
        for (var index = 0; index < lines.Length; index++)
        {
            var parts = lines[index].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0] != expected
                || await ResolveAsync(repoPath, parts[1], cancellationToken).ConfigureAwait(false) is not { } commit
                || (index == 0 && commit != current))
            {
                await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                return;
            }

            var parents = await _runner.RunAsync(
                repoPath, ["rev-list", "--parents", "-n", "1", commit],
                new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
            var parentCount = parents.StandardOutput.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length - 1;
            var parent = parentCount == 0 ? null
                : await ResolveAsync(repoPath, $"{commit}^{(parentCount > 1 ? mainline : 1)}", cancellationToken).ConfigureAwait(false);
            if ((parentCount > 0 && parent is null) || (parentCount > 1 && !hasMainline))
            {
                await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (index == 0)
            {
                continue;
            }

            var changes = parent is null
                ? await ReadWrittenAsync(repoPath, ["diff-tree", "--root", "--no-commit-id", "-r", state == RepoState.Reverting ? "-R" : "--no-ext-diff", commit], cancellationToken).ConfigureAwait(false)
                : await ReadWrittenAsync(repoPath, ["diff-tree", "-r", state == RepoState.Reverting ? commit : parent, state == RepoState.Reverting ? parent : commit], cancellationToken).ConfigureAwait(false);
            var additions = changes.Where(item => item.Status == 'A').Select(item => item.Path).ToList();
            var renameBase = state == RepoState.Reverting ? commit : parent;
            if (renameBase is not null && rules.Enabled)
            {
                await AddRelocatedAsync(repoPath, changes, renameBase, index: !skip, rules, "HEAD", cancellationToken).ConfigureAwait(false);
                var target = state == RepoState.Reverting ? parent! : commit;
                await AddReverseRelocatedAsync(repoPath, changes, renameBase, target, rules, index: !skip, cancellationToken).ConfigureAwait(false);
            }

            var renames = new List<(string Source, string Destination)>();
            if (parent is not null)
            {
                string[] direction = ["diff-tree", "-r", state == RepoState.Reverting ? commit : parent, state == RepoState.Reverting ? parent : commit];
                if (rules.Enabled)
                {
                    renames.AddRange(await ReadDirectoryRenamesAsync(
                        repoPath, direction, rules, cancellationToken).ConfigureAwait(false));
                }
                deleted.AddRange((await ReadCandidateDiffAsync(
                    repoPath, [.. direction, "--no-renames", "--diff-filter=D", "-z", "--"], cancellationToken).ConfigureAwait(false))
                    .Select(entry => (entry.Path, steps.Count)));
            }
            else if (state == RepoState.Reverting)
            {
                deleted.AddRange((await ReadCandidateDiffAsync(
                    repoPath, ["diff-tree", "--root", "--no-commit-id", "-r", "-R", commit, "--no-renames", "--diff-filter=D", "-z", "--"],
                    cancellationToken).ConfigureAwait(false)).Select(entry => (entry.Path, steps.Count)));
            }

            candidateCount += changes.Count + renames.Count;
            if (candidateCount + deleted.Count > MaxRelocationWork)
            {
                await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                return;
            }

            steps.Add(changes);
            stepAdditions.Add(additions);
            stepRenames.Add(renames);
            stepTrees.Add(state == RepoState.Reverting ? (commit, parent) : (parent, commit));
        }

        if (lines.Length == 0)
        {
            await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
        }

        var currentAdditions = new List<WrittenPath>();
        var currentRenames = new List<(string Source, string Destination)>();
        if (!skip)
        {
            var staged = await ReadCandidateDiffAsync(
                repoPath, ["diff-index", "--cached", "--no-renames", "--diff-filter=AMT", "-z", "HEAD", "--"], cancellationToken).ConfigureAwait(false);
            currentAdditions.AddRange(staged.Select(entry => new WrittenPath(entry.Path, entry.NewMode == SubmoduleMode, entry.Status)));
            if (rules.Enabled)
            {
                currentRenames.AddRange(await ReadDirectoryRenamesAsync(
                    repoPath, ["diff-index", "--cached", "HEAD"], rules, cancellationToken).ConfigureAwait(false));
            }
        }

        var tracked = skip
            ? (await ReadBoundedGitAsync(repoPath, ["ls-tree", "-r", "--name-only", "-z", "HEAD"], cancellationToken).ConfigureAwait(false))
                .Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal)
            : (await _git.ListFilesAsync(repoPath, ["--cached"], ".", cancellationToken).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        long work = 0;
        var evidenceChecks = 0;
        for (var step = 0; step < steps.Count; step++)
        {
            var changes = steps[step];
            if (rules.Enabled)
            {
                var pendingRenames = currentRenames.Concat(stepRenames.Take(step).SelectMany(items => items)).Distinct().ToList();
                var earlierAdditions = currentAdditions.Concat(steps.Take(step).SelectMany(items => items))
                    .Where(item => item.Status == 'A').ToList();
                await AddRelocatedPathsAsync(repoPath, earlierAdditions, stepRenames[step], cancellationToken).ConfigureAwait(false);
                changes.AddRange(earlierAdditions.Where(item => item.Status == 'T'));
                var priorDeletes = deleted.Where(item => item.Step < step).ToArray();
                foreach (var (source, deletedAt) in priorDeletes.Where(item => item.Path.Contains('/')))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    work += tracked.Count + 1L;
                    if (work > MaxRelocationWork)
                    {
                        await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    var folder = source[..(source.LastIndexOf('/') + 1)];
                    if (tracked.Any(path => path.StartsWith(folder, StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    for (var previous = deletedAt + 1; previous < step; previous++)
                    {
                        foreach (var destination in steps[previous].Where(item => item.Status == 'A'))
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (++work > MaxRelocationWork || pendingRenames.Count >= MaxRelocationWork)
                            {
                                await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                                return;
                            }

                            var before = stepTrees[deletedAt].Before;
                            var after = stepTrees[previous].After;
                            if (before is null || after is null || ++evidenceChecks > MaxRenameEvidenceChecks)
                            {
                                await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                                return;
                            }

                            if (await HasMoveEvidenceAsync(repoPath, before, after, source, destination.Path, rules, cancellationToken)
                                .ConfigureAwait(false))
                            {
                                AddDirectoryPairs(pendingRenames, source, destination.Path);
                            }
                        }
                    }
                }

                var relevantRenames = stepTrees[step].Before is { } stepBase
                    ? await ReadApplicableRenamesAsync(repoPath, pendingRenames, stepBase, cancellationToken).ConfigureAwait(false)
                    : [];

                await AddRelocatedPathsAsync(repoPath, changes, relevantRenames, cancellationToken).ConfigureAwait(false);
            }

            await ThrowIfLostAsync(repoPath, changes, cancellationToken).ConfigureAwait(false);
            foreach (var addition in stepAdditions[step])
            {
                tracked.Add(addition);
            }

            foreach (var deletion in deleted.Where(item => item.Step == step))
            {
                tracked.Remove(deletion.Path);
            }
        }
    }
    private async Task RefuseUnknownSequencerAsync(string repoPath, CancellationToken cancellationToken)
    {
        if (await HasLocalOnlyFilesAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("No files were changed. The remaining commits could not be checked for local file overwrites.");
        }
    }

    private async Task RefuseUncheckedAsync(string repoPath, string detail, CancellationToken cancellationToken)
    {
        if (await HasLocalOnlyFilesAsync(repoPath, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"No files were changed. {detail} could not be checked for local file overwrites.");
        }
    }

    private async Task<bool> HasLocalOnlyFilesAsync(string repoPath, CancellationToken cancellationToken)
    {
        var untracked = await _git.ListFilesAsync(repoPath, ["--others", "--exclude-standard"], ".", cancellationToken).ConfigureAwait(false);
        if (untracked.Count > 0)
        {
            return true;
        }

        var ignored = await _git.ListFilesAsync(repoPath, ["--others", "--ignored", "--exclude-standard"], ".", cancellationToken).ConfigureAwait(false);
        return ignored.Count > 0;
    }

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

    private async Task<List<WrittenPath>> ReadWrittenByRestOfRebaseAsync(string repoPath, bool skip, CancellationToken cancellationToken)
    {
        var rules = await ReadRenameRulesAsync(
            repoPath, await ReadRebaseRenameOptionsAsync(repoPath, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        var autostash = await ReadAutostashAsync(repoPath, skip, rules, cancellationToken).ConfigureAwait(false);
        var written = new List<WrittenPath>(autostash);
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
        if (resets.Count > 0)
        {
            await ThrowIfLostAsync(repoPath, written, cancellationToken).ConfigureAwait(false);
            await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
        }

        if (commits.Count > 0)
        {
            written.AddRange(await ReadWrittenByCommitsAsync(
                repoPath, ["--stdin", "--no-walk"], string.Concat(commits.Select(commit => commit + "\n")), cancellationToken).ConfigureAwait(false));
            var earlierAdditions = new List<WrittenPath>();
            var earlierRenames = new List<(string Source, string Destination)>();
            var renamesEnabled = rules.Enabled;
            var trackedOutput = await ReadBoundedGitAsync(
                repoPath, skip ? ["ls-tree", "-r", "--name-only", "-z", "HEAD"] : ["ls-files", "--cached", "-z"],
                cancellationToken).ConfigureAwait(false);
            var tracked = trackedOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
            if (tracked.Count > MaxRelocationWork)
            {
                await RefuseUncheckedAsync(repoPath, "The remaining commits", cancellationToken).ConfigureAwait(false);
                return written;
            }

            var deleted = new List<(string Path, string Base)>();
            var evidenceChecks = 0;
            long work = 0;
            foreach (var revision in commits)
            {
                var commit = await ResolveAsync(repoPath, revision, cancellationToken).ConfigureAwait(false);
                var parent = commit is null ? null : await ResolveAsync(repoPath, $"{commit}^", cancellationToken).ConfigureAwait(false);
                if (parent is not null)
                {
                    var changes = await ReadWrittenAsync(repoPath, ["diff-tree", "-r", parent, commit!], cancellationToken).ConfigureAwait(false);
                    if (renamesEnabled)
                    {
                        await AddRelocatedAsync(repoPath, changes, parent, index: !skip, rules, "HEAD", cancellationToken).ConfigureAwait(false);
                        await AddReverseRelocatedAsync(repoPath, changes, parent, commit!, rules, index: !skip, cancellationToken).ConfigureAwait(false);
                    }
                    var renamed = renamesEnabled
                        ? await ReadDirectoryRenamesAsync(repoPath, ["diff-tree", "-r", parent, commit!], rules, cancellationToken).ConfigureAwait(false)
                        : [];
                    var relevantRenames = await ReadApplicableRenamesAsync(repoPath, earlierRenames, parent, cancellationToken).ConfigureAwait(false);
                    await AddRelocatedPathsAsync(repoPath, changes, relevantRenames, cancellationToken).ConfigureAwait(false);
                    var relocatedEarlier = earlierAdditions.ToList();
                    await AddRelocatedPathsAsync(repoPath, relocatedEarlier, renamed, cancellationToken).ConfigureAwait(false);
                    await AddRelocatedPathsAsync(repoPath, autostash, renamed, cancellationToken).ConfigureAwait(false);
                    changes.AddRange(relocatedEarlier.Where(item => item.Status == 'T'));
                    earlierAdditions.AddRange(changes.Where(item => item.Status == 'A'));
                    earlierRenames.AddRange(renamed);
                    if (earlierAdditions.Count + deleted.Count > MaxRelocationWork)
                    {
                        await RefuseUncheckedAsync(repoPath, "The remaining commits", cancellationToken).ConfigureAwait(false);
                        return written;
                    }

                    written.AddRange(changes);
                    var entries = await ReadCandidateDiffAsync(
                        repoPath, ["diff-tree", "-r", parent, commit!, "--no-renames", "--diff-filter=AD", "-z", "--"],
                        cancellationToken).ConfigureAwait(false);
                    foreach (var entry in entries.Where(item => item.Status == 'D'))
                    {
                        if (tracked.Remove(entry.Path))
                        {
                            deleted.Add((entry.Path, parent));
                        }
                    }

                    foreach (var entry in entries.Where(item => item.Status == 'A'))
                    {
                        tracked.Add(entry.Path);
                        if (tracked.Count + deleted.Count > MaxRelocationWork)
                        {
                            await RefuseUncheckedAsync(repoPath, "The remaining commits", cancellationToken).ConfigureAwait(false);
                            return written;
                        }

                        if (!renamesEnabled)
                        {
                            continue;
                        }

                        foreach (var (source, oldBase) in deleted)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            work += tracked.Count + 1L;
                            if (work > MaxRelocationWork)
                            {
                                await RefuseUncheckedAsync(repoPath, "The remaining commits", cancellationToken).ConfigureAwait(false);
                                return written;
                            }

                            var slash = source.LastIndexOf('/');
                            if (slash < 1 || tracked.Any(path => path.StartsWith(source[..(slash + 1)], StringComparison.Ordinal)))
                            {
                                continue;
                            }

                            if (++evidenceChecks > MaxRenameEvidenceChecks)
                            {
                                await RefuseUncheckedAsync(repoPath, "The remaining commits", cancellationToken).ConfigureAwait(false);
                                return written;
                            }

                            if (await HasMoveEvidenceAsync(repoPath, oldBase, commit!, source, entry.Path, rules, cancellationToken).ConfigureAwait(false))
                            {
                                AddDirectoryPairs(earlierRenames, source, entry.Path);
                            }
                        }
                    }
                }
            }

            var stash = await ReadRebaseAutostashCommitAsync(repoPath, cancellationToken).ConfigureAwait(false);
            if (renamesEnabled && stash is not null)
            {
                var stashBase = await ResolveAsync(repoPath, $"{stash}^1", cancellationToken).ConfigureAwait(false);
                if (stashBase is null)
                {
                    await RefuseUncheckedAsync(repoPath, "The rebase autostash", cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    var stashBaseOutput = await ReadBoundedGitAsync(
                        repoPath, ["ls-tree", "-r", "--name-only", "-z", stashBase], cancellationToken).ConfigureAwait(false);
                    var stashBasePaths = stashBaseOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
                    var replayAdditions = earlierAdditions.Where(item => tracked.Contains(item.Path) && !stashBasePaths.Contains(item.Path)).ToList();
                    var stashRenames = await ReadDirectoryRenamesAsync(
                        repoPath, ["diff-tree", "-r", stashBase, stash], rules, cancellationToken).ConfigureAwait(false);
                    await AddRelocatedPathsAsync(repoPath, replayAdditions, stashRenames, cancellationToken).ConfigureAwait(false);
                    written.AddRange(replayAdditions.Where(item => item.Status == 'T'));
                }
            }
        }

        written.AddRange(autostash);
        return written;
    }
    private async Task<List<(string Source, string Destination)>> ReadApplicableRenamesAsync(
        string repoPath, IEnumerable<(string Source, string Destination)> renames, string baseCommit, CancellationToken cancellationToken)
    {
        var applicable = new List<(string Source, string Destination)>();
        var checkedCount = 0;
        foreach (var rename in renames.Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++checkedCount > MaxRenameEvidenceChecks)
            {
                await RefuseUncheckedAsync(repoPath, "The remaining commits", cancellationToken).ConfigureAwait(false);
                return applicable;
            }

            if (await HasFilesAsync(repoPath, baseCommit, rename.Source, cancellationToken).ConfigureAwait(false))
            {
                applicable.Add(rename);
            }
        }

        return applicable;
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
                var trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                {
                    continue;
                }

                var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                switch (parts[0])
                {
                    case "pick" or "p" or "reword" or "r" or "edit" or "e":
                        if (parts.Length >= 2)
                        {
                            commits.Add(parts[1]);
                        }
                        else
                        {
                            await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                        }

                        break;
                    case "squash" or "s" or "fixup" or "f":
                        if (parts.Length >= 3 && parts[1] is "-C" or "-c")
                        {
                            commits.Add(parts[2]);
                        }
                        else if (parts.Length >= 2 && parts[1] is not ("-C" or "-c"))
                        {
                            commits.Add(parts[1]);
                        }
                        else
                        {
                            await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                        }

                        break;
                    case "merge" or "m":
                        if (parts.Length >= 3 && parts[1] is "-C" or "-c")
                        {
                            commits.Add(parts[2]);
                        }
                        else
                        {
                            // A plain merge takes the files of another label; the todo does not say which.
                            await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                        }

                        break;
                    case "reset" or "t":
                        if (parts.Length >= 2)
                        {
                            resets.Add(parts[1]);
                        }
                        else
                        {
                            await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
                        }

                        break;
                    case "exec" or "x" when RebaseTodoWriter.IsMessageCommand(trimmed[parts[0].Length..].TrimStart()):
                        break;
                    case "label" or "l" or "drop" or "d" or "break" or "b":
                        break;
                    default:
                        // "exec", "update-ref" and anything newer can change the working tree in ways not modelled here.
                        await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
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
    private Task<List<WrittenPath>> ReadAutostashAsync(string repoPath, RenameRules rules, CancellationToken cancellationToken) =>
        ReadAutostashAsync(repoPath, skip: false, rules, cancellationToken);

    private async Task<List<WrittenPath>> ReadAutostashAsync(string repoPath, bool skip, RenameRules rules, CancellationToken cancellationToken)
    {
        var stash = await ReadRebaseAutostashCommitAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (stash is not null)
        {
            var changes = await ReadWrittenAsync(repoPath, ["diff-tree", "-r", $"{stash}^1", stash], cancellationToken).ConfigureAwait(false);
            await AddRelocatedAsync(repoPath, changes, $"{stash}^1", index: !skip, rules, "HEAD", cancellationToken).ConfigureAwait(false);
            await AddReverseRelocatedAsync(repoPath, changes, $"{stash}^1", stash, rules, index: !skip, cancellationToken).ConfigureAwait(false);
            return changes;
        }

        return [];
    }

    private async Task<string?> ReadRebaseAutostashCommitAsync(string repoPath, CancellationToken cancellationToken)
    {
        foreach (var name in new[] { "rebase-merge/autostash", "rebase-apply/autostash" })
        {
            var path = await ReadGitPathAsync(repoPath, name, cancellationToken).ConfigureAwait(false);
            if (File.Exists(path))
            {
                return (await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)).Trim();
            }
        }

        return null;
    }

    private async Task ForCommitAsync(string repoPath, string sha, string[] options, CancellationToken cancellationToken)
    {
        if (await ResolveAsync(repoPath, sha, cancellationToken).ConfigureAwait(false) is { } commit)
        {
            var changes = await ReadWrittenAsync(repoPath, ["diff-tree", "--root", "--no-commit-id", "-r", .. options, commit], cancellationToken)
                .ConfigureAwait(false);
            var rules = await ReadRenameRulesAsync(repoPath, DefaultRenames, cancellationToken).ConfigureAwait(false);
            var renameBase = options.Length == 0 ? await ResolveAsync(repoPath, $"{commit}^", cancellationToken).ConfigureAwait(false) : commit;
            if (renameBase is not null)
            {
                await AddRelocatedAsync(repoPath, changes, renameBase, rules, cancellationToken).ConfigureAwait(false);
                var target = options.Length == 0 ? commit : await ResolveAsync(repoPath, $"{commit}^", cancellationToken).ConfigureAwait(false);
                if (target is not null)
                {
                    await AddReverseRelocatedAsync(repoPath, changes, renameBase, target, rules, cancellationToken).ConfigureAwait(false);
                }
            }

            await ThrowIfLostAsync(repoPath, changes, renameBase, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task AddRelocatedAsync(string repoPath, List<WrittenPath> written, string baseCommit, RenameRules rules, CancellationToken cancellationToken) =>
        AddRelocatedAsync(repoPath, written, baseCommit, index: true, rules, "HEAD", cancellationToken);

    private async Task AddReverseRelocatedAsync(
        string repoPath, List<WrittenPath> written, string baseCommit, string target, RenameRules rules, CancellationToken cancellationToken) =>
        await AddReverseRelocatedAsync(repoPath, written, baseCommit, target, rules, index: true, cancellationToken).ConfigureAwait(false);

    private async Task AddReverseRelocatedAsync(
        string repoPath, List<WrittenPath> written, string baseCommit, string target, RenameRules rules, bool index, CancellationToken cancellationToken)
    {
        if (!rules.Enabled)
        {
            return;
        }

        var current = await ReadWrittenAsync(
            repoPath, index ? ["diff-index", "--cached", baseCommit] : ["diff-tree", "-r", baseCommit, "HEAD"], cancellationToken).ConfigureAwait(false);
        current.RemoveAll(item => item.Status != 'A');
        if (current.Count == 0)
        {
            return;
        }

        await AddRelocatedPathsAsync(
            repoPath, current,
            await ReadDirectoryRenamesAsync(repoPath, ["diff-tree", "-r", baseCommit, target], rules, cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        written.AddRange(current.Where(item => item.Status == 'T'));
    }

    private async Task AddRelocatedAsync(string repoPath, List<WrittenPath> written, string baseCommit, bool index, RenameRules rules, string tree, CancellationToken cancellationToken)
    {
        var added = written.Where(item => item.Status == 'A' && item.Path.Contains('/')).ToArray();
        if (added.Length == 0 || !rules.Enabled)
        {
            return;
        }

        var commands = new List<string[]> { new[] { "diff-tree", "-r", baseCommit, tree } };
        if (index)
        {
            commands.Add(["diff-index", "--cached", baseCommit]);
        }

        foreach (var command in commands)
        {
            await AddRelocatedPathsAsync(
                repoPath, written,
                await ReadDirectoryRenamesAsync(repoPath, command, rules, cancellationToken).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<RenameRules> ReadRenameRulesAsync(string repoPath, RenameSelection selection, CancellationToken cancellationToken)
    {
        var settings = await ReadSettingsAsync(
            repoPath,
            @"^(merge\.directoryrenames|merge\.renames|diff\.renames|merge\.renamelimit|diff\.renamelimit)$",
            cancellationToken).ConfigureAwait(false);
        var directory = LastSetting(settings, "merge.directoryrenames");
        var renames = LastSetting(settings, "merge.renames") ?? LastSetting(settings, "diff.renames");
        var limitValue = LastSetting(settings, "merge.renamelimit") ?? LastSetting(settings, "diff.renamelimit");
        var directoryEnabled = true;
        if (directory is not null)
        {
            directoryEnabled = (await ParseRenameSwitchAsync(
                repoPath, directory, allowThreshold: false, allowConflict: true, cancellationToken).ConfigureAwait(false)).Enabled;
        }

        var (renameEnabled, renameThreshold) = renames is null
            ? (true, (string?)null)
            : await ParseRenameSwitchAsync(repoPath, renames, allowThreshold: true, allowConflict: false, cancellationToken).ConfigureAwait(false);
        var option = selection.Option;
        if (!selection.Override && renameThreshold is { } threshold && option == DefaultRenameOption)
        {
            option = $"--find-renames={threshold}";
        }

        var limit = limitValue is null
            ? DefaultRenameLimit
            : await ParseRenameLimitAsync(repoPath, limitValue, cancellationToken).ConfigureAwait(false);
        var enabled = selection.Enabled && directoryEnabled && (selection.Override || renameEnabled);
        return new RenameRules(option, limit, enabled);
    }

    private async Task<(bool Enabled, string? Threshold)> ParseRenameSwitchAsync(
        string repoPath, string value, bool allowThreshold, bool allowConflict, CancellationToken cancellationToken)
    {
        if (TryParseRenameSwitch(value, allowThreshold, allowConflict, out var enabled, out var threshold))
        {
            return (enabled, threshold);
        }

        await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
        return (true, null);
    }

    private static bool TryParseRenameSwitch(string value, bool allowThreshold, bool allowConflict, out bool enabled, out string? threshold)
    {
        threshold = null;
        var trimmed = value.Trim();
        if (trimmed.Length == 0
            || trimmed.Equals("false", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("no", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("off", StringComparison.OrdinalIgnoreCase)
            || trimmed == "0")
        {
            enabled = false;
            return true;
        }

        if (trimmed.Equals("true", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("on", StringComparison.OrdinalIgnoreCase)
            || trimmed == "1"
            || trimmed.Equals("copies", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("copy", StringComparison.OrdinalIgnoreCase)
            || (allowConflict && trimmed.Equals("conflict", StringComparison.OrdinalIgnoreCase)))
        {
            enabled = true;
            return true;
        }

        if (int.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
        {
            enabled = number != 0;
            return true;
        }

        if (allowThreshold && IsValidRenameThreshold(trimmed))
        {
            enabled = true;
            threshold = trimmed;
            return true;
        }

        enabled = true;
        return false;
    }

    private static bool IsValidRenameThreshold(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        if (value[^1] == '%')
        {
            var number = value[..^1];
            return IsUnsignedDecimal(number)
                && double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent)
                && percent is >= 0 and <= 100;
        }

        if (!IsUnsignedDecimal(value)
            || !double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var score))
        {
            return false;
        }

        return value.Contains('.') ? score is >= 0 and <= 1 : score is >= 0 and <= 100;
    }

    private static bool IsUnsignedDecimal(string value)
    {
        var dot = false;
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsAsciiDigit(character))
            {
                continue;
            }

            if (character != '.' || dot || index == 0 || index == value.Length - 1)
            {
                return false;
            }

            dot = true;
        }

        return value.Length > 0;
    }

    private async Task<int> ParseRenameLimitAsync(string repoPath, string value, CancellationToken cancellationToken)
    {
        if (TryParseRenameLimit(value, out var limit))
        {
            return limit;
        }

        await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
        return DefaultRenameLimit;
    }

    private static bool TryParseRenameLimit(string value, out int limit)
    {
        limit = DefaultRenameLimit;
        var text = value.Trim();
        if (text.Length == 0)
        {
            return false;
        }

        long factor = 1;
        var last = char.ToLowerInvariant(text[^1]);
        if (last is 'k' or 'm' or 'g')
        {
            factor = last switch { 'k' => 1024L, 'm' => 1024L * 1024L, _ => 1024L * 1024L * 1024L };
            text = text[..^1];
        }

        if (text.Length == 0
            || !long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || number > int.MaxValue / factor)
        {
            return false;
        }

        limit = (int)(number * factor);
        return true;
    }

    private static string? LastSetting(List<(string Key, string Value)> settings, string key)
    {
        for (var index = settings.Count - 1; index >= 0; index--)
        {
            if (settings[index].Key == key)
            {
                return settings[index].Value;
            }
        }

        return null;
    }

    private static RenameRules CombineRenameRules(RenameRules first, RenameRules second)
    {
        var option = RenameThresholdScore(first.Option) <= RenameThresholdScore(second.Option) ? first.Option : second.Option;
        var limit = first.Limit == 0 || second.Limit == 0 ? 0 : Math.Min(first.Limit, second.Limit);
        return new RenameRules(option, limit, first.Enabled || second.Enabled);
    }

    private static double RenameThresholdScore(string option)
    {
        var equals = option.IndexOf('=');
        if (equals < 0)
        {
            return 0.5;
        }

        var value = option[(equals + 1)..];
        if (value.EndsWith('%'))
        {
            return double.TryParse(value[..^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent)
                ? percent / 100
                : 0.5;
        }

        if (!double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var score))
        {
            return 0.5;
        }

        return value.Contains('.') ? score : score / 100;
    }

    private async Task<List<(string Source, string Destination)>> ReadDirectoryRenamesAsync(
        string repoPath, string[] command, RenameRules rules, CancellationToken cancellationToken)
    {
        if (!rules.Enabled)
        {
            return [];
        }

        var candidates = await ReadCandidateDiffAsync(
            repoPath, [.. command, "--no-renames", "--diff-filter=AD", "-z", "--"], cancellationToken).ConfigureAwait(false);
        if (rules.Limit > 0 && candidates.Count > rules.Limit)
        {
            await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
            return [];
        }

        var result = await ReadBoundedGitAsync(
            repoPath, [.. command, rules.Option, $"-l{rules.Limit}", "--rename-empty", "--diff-filter=R", "-z", "--"],
            cancellationToken).ConfigureAwait(false);
        var directories = await ReadDirectoryPairsAsync(
            repoPath,
            result.Split('\0').Chunk(3).Where(fields => fields.Length == 3).Select(fields => (fields[1], fields[2])),
            cancellationToken).ConfigureAwait(false);

        var sourcesWithFiles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in directories.Select(item => item.Source).Distinct(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (command[0] == "diff-index")
            {
                if ((await _git.ListFilesAsync(repoPath, ["--cached"], source, cancellationToken).ConfigureAwait(false)).Count > 0)
                {
                    sourcesWithFiles.Add(source);
                }
            }
            else if (await HasFilesAsync(repoPath, command[^1], source, cancellationToken).ConfigureAwait(false))
            {
                sourcesWithFiles.Add(source);
            }
        }

        directories.RemoveAll(item => sourcesWithFiles.Contains(item.Source));
        return directories;
    }

    private async Task<List<(string Source, string Destination)>> ReadDirectoryPairsAsync(
        string repoPath, IEnumerable<(string Source, string Destination)> renames, CancellationToken cancellationToken)
    {
        var directories = new List<(string Source, string Destination)>();
        foreach (var (source, destination) in renames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (directories.Count >= MaxRelocationWork)
            {
                await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
                return [];
            }

            AddDirectoryPairs(directories, source, destination);
        }

        return directories;
    }

    private async Task<bool> HasFilesAsync(string repoPath, string tree, string folder, CancellationToken cancellationToken)
    {
        var files = await _runner.RunAsync(
            repoPath, ["ls-tree", "-r", "--name-only", "-z", tree, "--", folder],
            new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return files.StandardOutput.Length > 0;
    }

    private async Task<bool> HasMoveEvidenceAsync(
        string repoPath,
        string before,
        string after,
        string source,
        string destination,
        RenameRules rules,
        CancellationToken cancellationToken)
    {
        var copyOption = rules.Option.Replace("--find-renames", "--find-copies", StringComparison.Ordinal);
        var result = await _runner.RunAsync(
            repoPath,
            ["diff-tree", "-r", before, after, rules.Option, copyOption, "--find-copies-harder",
                $"-l{rules.Limit}", "--rename-empty", "--diff-filter=RC", "-z", "--", source, destination],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Split('\0').Chunk(3)
            .Any(fields => fields.Length == 3 && fields[1] == source && fields[2] == destination);
    }
    private static void AddDirectoryPairs(List<(string Source, string Destination)> directories, string source, string destination)
    {
        var sourceSlash = source.LastIndexOf('/');
        var destinationSlash = destination.LastIndexOf('/');
        while (sourceSlash > 0)
        {
            directories.Add((source[..(sourceSlash + 1)], destination[..(destinationSlash + 1)]));
            if (destinationSlash < 0)
            {
                break;
            }

            var previousSource = source.LastIndexOf('/', sourceSlash - 1);
            var previousDestination = destination.LastIndexOf('/', destinationSlash - 1);
            if (previousSource < 0 || previousDestination < 0
                || !source.AsSpan(previousSource + 1, sourceSlash - previousSource)
                    .SequenceEqual(destination.AsSpan(previousDestination + 1, destinationSlash - previousDestination)))
            {
                break;
            }

            sourceSlash = previousSource;
            destinationSlash = previousDestination;
        }
    }

    private async Task AddRelocatedPathsAsync(
        string repoPath, List<WrittenPath> written, IEnumerable<(string Source, string Destination)> directories, CancellationToken cancellationToken)
    {
        var candidates = written.Where(item => item.Status is 'A' or 'T').ToList();
        var paths = candidates.Select(item => item.Path).ToHashSet(StringComparer.Ordinal);
        var work = 0;
        foreach (var (source, destination) in directories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            work += candidates.Count;
            if (work > MaxRelocationWork)
            {
                await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
                return;
            }

            foreach (var item in candidates.Where(item => item.Path.StartsWith(source, StringComparison.Ordinal)).ToArray())
            {
                var path = destination + item.Path[source.Length..];
                if (paths.Add(path))
                {
                    var relocated = new WrittenPath(path, item.IsSubmodule, 'T');
                    written.Add(relocated);
                    candidates.Add(relocated);
                }
            }
        }
    }

    /// <summary>The paths that the new side of the diff has and the old side does not have in this form.</summary>
    private async Task<List<WrittenPath>> ReadWrittenAsync(
        string repoPath,
        string[] diff,
        CancellationToken cancellationToken) =>
        (await ReadCandidateDiffAsync(repoPath, [.. diff, "--no-renames", "--diff-filter=AMT", "-z", "--"], cancellationToken)
            .ConfigureAwait(false))
        .Select(entry => new WrittenPath(entry.Path, entry.NewMode == SubmoduleMode, entry.Status))
        .ToList();

    private async Task<List<(string OldMode, string NewMode, char Status, string Path)>> ReadCandidateDiffAsync(
        string repoPath, string[] arguments, CancellationToken cancellationToken) =>
        await ReadCandidateDiffAsync(repoPath, arguments, standardInput: null, cancellationToken).ConfigureAwait(false);

    private async Task<List<(string OldMode, string NewMode, char Status, string Path)>> ReadCandidateDiffAsync(
        string repoPath, string[] arguments, string? standardInput, CancellationToken cancellationToken)
    {
        var output = await ReadBoundedGitAsync(repoPath, arguments, standardInput, cancellationToken).ConfigureAwait(false);
        var fields = output.Split('\0');
        var entries = new List<(string, string, char, string)>();
        for (var index = 0; index + 1 < fields.Length; index += 2)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entries.Count >= MaxRelocationWork)
            {
                await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
                return entries;
            }

            var header = fields[index];
            entries.Add((header[1..7], header[8..14], header[^1], fields[index + 1]));
        }

        return entries;
    }

    private Task<string> ReadBoundedGitAsync(string repoPath, string[] arguments, CancellationToken cancellationToken) =>
        ReadBoundedGitAsync(repoPath, arguments, standardInput: null, cancellationToken);

    private async Task<string> ReadBoundedGitAsync(string repoPath, string[] arguments, string? standardInput, CancellationToken cancellationToken)
    {
        using var budget = new PatchReadBudget(maxOutputBytes: MaxCandidateBytes, maxLineBytes: MaxCandidateBytes, timeout: _runner.CheckLimit);
        using var output = new PatchReadStream(budget);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.TimeoutToken);
        try
        {
            await _runner.RunToStreamAsync(
                repoPath, arguments, output, new GitOptions { BackgroundRead = true, KillOnCancel = true, StandardInput = standardInput },
                linked.Token).ConfigureAwait(false);
            return Encoding.UTF8.GetString(output.ToArray());
        }
        catch (Exception exception) when (exception is PatchReadLimitException or PatchReadTimedOutException)
        {
            await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
            return string.Empty;
        }
        catch (OperationCanceledException) when (budget.IsTimedOut && !cancellationToken.IsCancellationRequested)
        {
            await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
            return string.Empty;
        }
    }

    /// <summary>The paths of the commit that the index does not have, or has as a submodule.</summary>
    private async Task<List<WrittenPath>> ReadMissingInIndexAsync(
        string repoPath,
        string commit,
        CancellationToken cancellationToken) =>
        (await ReadCandidateDiffAsync(
            repoPath, ["diff-index", "--cached", "--no-renames", "--diff-filter=DT", "-z", commit, "--"], cancellationToken)
            .ConfigureAwait(false))
        .Where(entry => entry.Status == 'D' || entry.NewMode == SubmoduleMode)
        .Select(entry => new WrittenPath(entry.Path, entry.OldMode == SubmoduleMode, 'A'))
        .ToList();

    private async Task<List<WrittenPath>> ReadWrittenByCommitsAsync(
        string repoPath,
        string[] range,
        string? standardInput,
        CancellationToken cancellationToken) =>
        (await ReadCandidateDiffAsync(
            repoPath,
            ["-c", "log.showRoot=true", "log", .. range, "--no-show-signature", "--format=", "--raw", "--diff-merges=separate", "--no-renames", "--diff-filter=AMT", "-z", "--"],
            standardInput,
            cancellationToken).ConfigureAwait(false))
        .Select(entry => new WrittenPath(entry.Path, entry.NewMode == SubmoduleMode, entry.Status))
        .ToList();

    // A replay checks out its base, then writes what each commit adds or changes.
    private async Task ThrowIfReplayLosesAsync(
        string repoPath, string? onto, string[] range, bool autostash, CancellationToken cancellationToken)
    {
        var written = await ReadWrittenByCommitsAsync(repoPath, range, standardInput: null, cancellationToken).ConfigureAwait(false);
        var rules = await ReadRenameRulesAsync(repoPath, DefaultRenames, cancellationToken).ConfigureAwait(false);
        var renamePairs = new List<(string Source, string Destination)>();
        if (onto is not null)
        {
            written.AddRange(await ReadMissingInIndexAsync(repoPath, onto, cancellationToken).ConfigureAwait(false));
            var mergeBase = await ReadMergeBaseAsync(repoPath, "HEAD", onto, cancellationToken).ConfigureAwait(false);
            if (mergeBase is not null && rules.Enabled)
            {
                renamePairs.AddRange(await ReadDirectoryRenamesAsync(
                    repoPath, ["diff-tree", "-r", mergeBase, onto], rules, cancellationToken).ConfigureAwait(false));
            }

            var earlierAdditions = new List<WrittenPath>();
            foreach (var step in await ReadReplayStepsAsync(repoPath, onto, range, rules, cancellationToken).ConfigureAwait(false))
            {
                var changes = step.Changes;
                await AddRelocatedPathsAsync(repoPath, changes, step.OntoRenames, cancellationToken).ConfigureAwait(false);
                await AddRelocatedPathsAsync(repoPath, changes, step.EarlierRenames, cancellationToken).ConfigureAwait(false);
                if (step.Renames.Count > 0)
                {
                    renamePairs.AddRange(step.Renames);
                    var prior = earlierAdditions.ToList();
                    await AddRelocatedPathsAsync(repoPath, prior, step.Renames, cancellationToken).ConfigureAwait(false);
                    changes.AddRange(prior.Where(item => item.Status == 'T'));
                    changes.AddRange(step.RelocatedFromOnto);
                }

                earlierAdditions.AddRange(changes.Where(item => item.Status == 'A'));
                written.AddRange(changes);
            }
        }

        if (autostash)
        {
            await AddAutostashRisksAsync(repoPath, written, renamePairs, cancellationToken).ConfigureAwait(false);
        }

        await ThrowIfLostAsync(repoPath, written, cancellationToken).ConfigureAwait(false);
    }

    // A branch can have hundreds of commits, so each kind of diff is one git process for all of them.
    private async Task<List<ReplayStep>> ReadReplayStepsAsync(
        string repoPath, string onto, string[] range, RenameRules rules, CancellationToken cancellationToken)
    {
        var commits = await _runner.RunAsync(
            repoPath, ["rev-list", "--reverse", "--parents", .. range, "--"], new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken).ConfigureAwait(false);

        // "<commit> <parent> <parent>..."
        var steps = commits.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' '))
            .Where(ids => ids.Length > 1)
            .Select(ids => new ReplayStep(ids[0], ids[1]))
            .ToList();
        var renaming = new List<ReplayStep>();
        await ReadPairDiffsAsync(
            repoPath,
            steps.Select(step => (step.Parent, step.Commit)).ToList(),
            ["--no-renames", "--diff-filter=ADMT"],
            async (index, entries) =>
            {
                steps[index].Changes.AddRange(entries.Where(entry => entry.Status != 'D')
                    .Select(entry => new WrittenPath(entry.Path, entry.NewMode == SubmoduleMode, entry.Status)));
                if (await CanHaveRenamesAsync(repoPath, entries, rules, cancellationToken).ConfigureAwait(false))
                {
                    renaming.Add(steps[index]);
                }
            },
            cancellationToken).ConfigureAwait(false);
        if (!rules.Enabled)
        {
            return steps;
        }

        string[] renameOptions = [rules.Option, $"-l{rules.Limit}", "--rename-empty", "--diff-filter=R"];
        await ReadPairDiffsAsync(
            repoPath,
            renaming.Select(step => (step.Parent, step.Commit)).ToList(),
            renameOptions,
            async (index, entries) => renaming[index].Renames = await ReadDirectoryPairsAsync(
                repoPath, entries.Select(entry => (entry.Path, entry.NewPath!)), cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

        // Only a folder that is empty after the renames moved as a whole.
        var kept = await ReadExistingFoldersAsync(
            repoPath, renaming.SelectMany(step => step.Renames.Select(item => (step.Commit, item.Source))), cancellationToken).ConfigureAwait(false);
        foreach (var step in renaming)
        {
            step.Renames.RemoveAll(item => kept.Contains((step.Commit, item.Source)));
        }

        await AddEarlierRenamesAsync(repoPath, steps, cancellationToken).ConfigureAwait(false);

        var relocating = steps.Where(step => step.Renames.Count > 0 || step.AddsInFolder).ToList();
        var ontoRenaming = new List<ReplayStep>();
        await ReadPairDiffsAsync(
            repoPath,
            relocating.Select(step => (step.Parent, onto)).ToList(),
            ["--no-renames", "--diff-filter=AD"],
            async (index, entries) =>
            {
                var step = relocating[index];
                if (step.AddsInFolder && await CanHaveRenamesAsync(repoPath, entries, rules, cancellationToken).ConfigureAwait(false))
                {
                    ontoRenaming.Add(step);
                }

                if (step.Renames.Count > 0)
                {
                    var added = entries.Where(entry => entry.Status == 'A')
                        .Select(entry => new WrittenPath(entry.Path, entry.NewMode == SubmoduleMode, entry.Status))
                        .ToList();
                    await AddRelocatedPathsAsync(repoPath, added, step.Renames, cancellationToken).ConfigureAwait(false);
                    step.RelocatedFromOnto = added.Where(item => item.Status == 'T').ToList();
                }
            },
            cancellationToken).ConfigureAwait(false);

        await ReadPairDiffsAsync(
            repoPath,
            ontoRenaming.Select(step => (step.Parent, onto)).ToList(),
            renameOptions,
            async (index, entries) => ontoRenaming[index].OntoRenames = await ReadDirectoryPairsAsync(
                repoPath, entries.Select(entry => (entry.Path, entry.NewPath!)), cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        var ontoKept = await ReadExistingFoldersAsync(
            repoPath, ontoRenaming.SelectMany(step => step.OntoRenames.Select(item => (onto, item.Source))), cancellationToken).ConfigureAwait(false);
        foreach (var step in ontoRenaming)
        {
            step.OntoRenames.RemoveAll(item => ontoKept.Contains((onto, item.Source)));
        }

        return steps;
    }

    private async Task AddEarlierRenamesAsync(string repoPath, List<ReplayStep> steps, CancellationToken cancellationToken)
    {
        var earlier = new List<(string Source, string Destination)>();
        foreach (var step in steps)
        {
            if (step.Changes.Any(item => item.Status is 'A' or 'T'))
            {
                if (earlier.Count > MaxRenameEvidenceChecks)
                {
                    await RefuseUncheckedAsync(repoPath, "The remaining commits", cancellationToken).ConfigureAwait(false);
                    return;
                }

                step.EarlierRenames = [.. earlier];
            }

            earlier = earlier.Concat(step.Renames).Distinct().ToList();
        }

        var existing = await ReadExistingFoldersAsync(
            repoPath, steps.SelectMany(step => step.EarlierRenames.Select(item => (step.Parent, item.Source))), cancellationToken).ConfigureAwait(false);
        foreach (var step in steps)
        {
            step.EarlierRenames.RemoveAll(item => !existing.Contains((step.Parent, item.Source)));
        }
    }

    /// <param name="folders">Commits and folders. The name of a folder ends with "/".</param>
    private async Task<HashSet<(string Commit, string Folder)>> ReadExistingFoldersAsync(
        string repoPath, IEnumerable<(string Commit, string Folder)> folders, CancellationToken cancellationToken)
    {
        var existing = new HashSet<(string Commit, string Folder)>();
        var names = new List<(string Commit, string Folder)>();
        foreach (var item in folders.Distinct())
        {
            // "cat-file" reads one name per line and drops a CR at its end.
            if (item.Folder.IndexOfAny(['\r', '\n']) < 0)
            {
                names.Add(item);
            }
            else if (await HasFilesAsync(repoPath, item.Commit, item.Folder, cancellationToken).ConfigureAwait(false))
            {
                existing.Add(item);
            }
        }

        if (names.Count == 0)
        {
            return existing;
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["cat-file", "--batch-check=%(objecttype)"],
            new GitOptions
            {
                BackgroundRead = true,
                StandardInput = string.Concat(names.Select(item => $"{item.Commit}:{item.Folder.TrimEnd('/')}\n")),
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // "tree", another type, or "<name> missing"
        existing.UnionWith(names.Zip(result.StandardOutput.Split('\n')).Where(item => item.Second == "tree").Select(item => item.First));
        return existing;
    }

    // git finds a rename only between a deleted and an added file.
    private async Task<bool> CanHaveRenamesAsync(
        string repoPath, List<PairChange> changes, RenameRules rules, CancellationToken cancellationToken)
    {
        var added = changes.Count(change => change.Status == 'A');
        var deleted = changes.Count(change => change.Status == 'D');
        if (rules.Enabled && rules.Limit > 0 && added + deleted > rules.Limit)
        {
            await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
            return false;
        }

        return added > 0 && deleted > 0;
    }

    /// <summary>Compares many pairs of commits with one git process. The limits apply to each pair.</summary>
    /// <param name="onDiff">Gets the index of each pair and its changes, in the order of the pairs.</param>
    private async Task ReadPairDiffsAsync(
        string repoPath,
        List<(string Old, string New)> pairs,
        string[] options,
        Func<int, List<PairChange>, Task> onDiff,
        CancellationToken cancellationToken)
    {
        if (pairs.Count == 0)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(PairTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        // git compares the first commit of a line with the second one, as if that was its parent.
        var input = string.Concat(pairs.Select(pair => $"{pair.New} {pair.Old}\n"));
        var index = -1;
        var bytes = 0L;
        var changes = new List<PairChange>();
        string? header = null;
        string? oldPath = null;
        try
        {
            await foreach (var field in _runner.StreamAsync(
                repoPath,
                ["diff-tree", "--stdin", "--always", "-r", .. options, "-z", "--"],
                '\0',
                new GitOptions { BackgroundRead = true, StandardInput = input },
                linked.Token).ConfigureAwait(false))
            {
                // "<new commit>" NUL, then for each file ":<modes, shas and status>" NUL "<path>" NUL, and for a rename "<new path>" NUL.
                if (header is null && !field.StartsWith(':'))
                {
                    await CompleteAsync().ConfigureAwait(false);
                    index++;
                    continue;
                }

                bytes += Encoding.UTF8.GetByteCount(field) + 1;
                if (bytes > MaxCandidateBytes || changes.Count >= MaxRelocationWork)
                {
                    await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
                    return;
                }

                if (header is null)
                {
                    header = field;
                    continue;
                }

                var status = header[header.LastIndexOf(' ') + 1];
                if (status == 'R' && oldPath is null)
                {
                    oldPath = field;
                    continue;
                }

                changes.Add(new PairChange(header[8..14], status, oldPath ?? field, oldPath is null ? null : field));
                header = null;
                oldPath = null;
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
            return;
        }

        await CompleteAsync().ConfigureAwait(false);
        if (index != pairs.Count - 1)
        {
            // git skips a line with an object that it cannot read.
            await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
        }

        async Task CompleteAsync()
        {
            if (index >= 0)
            {
                timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                await onDiff(index, changes).ConfigureAwait(false);
                timeout.CancelAfter(PairTimeout);
            }

            changes = [];
            bytes = 0;
        }
    }

    private async Task AddAutostashRisksAsync(
        string repoPath,
        List<WrittenPath> written,
        List<(string Source, string Destination)> renamePairs,
        CancellationToken cancellationToken)
    {
        if (renamePairs.Count == 0)
        {
            return;
        }

        var local = new List<WrittenPath>();
        var staged = await ReadCandidateDiffAsync(
            repoPath, ["diff-index", "--cached", "--no-renames", "--diff-filter=AMT", "-z", "HEAD", "--"], cancellationToken).ConfigureAwait(false);
        local.AddRange(staged.Select(entry => new WrittenPath(entry.Path, entry.NewMode == SubmoduleMode, 'A')));
        var unstaged = await ReadCandidateDiffAsync(
            repoPath, ["diff-files", "--no-renames", "--diff-filter=AMT", "-z", "--"], cancellationToken).ConfigureAwait(false);
        local.AddRange(unstaged.Select(entry => new WrittenPath(entry.Path, entry.NewMode == SubmoduleMode, 'A')));
        if (local.Count == 0)
        {
            return;
        }

        var directions = renamePairs
            .Concat(renamePairs.Select(item => (Source: item.Destination, Destination: item.Source)))
            .Distinct()
            .ToList();
        await AddRelocatedPathsAsync(repoPath, local, directions, cancellationToken).ConfigureAwait(false);
        written.AddRange(local.Where(item => item.Status == 'T'));
    }

    private async Task<bool> AutostashEnabledAsync(string repoPath, CancellationToken cancellationToken)
    {
        var settings = await ReadSettingsAsync(repoPath, @"^rebase\.autostash$", cancellationToken).ConfigureAwait(false);
        return settings.Count > 0
            && TryParseRenameSwitch(settings[^1].Value, allowThreshold: false, allowConflict: false, out var enabled, out _)
            && enabled;
    }

    private async Task<bool> MergeAutostashEnabledAsync(string repoPath, CancellationToken cancellationToken)
    {
        var settings = await ReadSettingsAsync(repoPath, @"^merge\.autostash$", cancellationToken).ConfigureAwait(false);
        return settings.Count > 0
            && TryParseRenameSwitch(settings[^1].Value, allowThreshold: false, allowConflict: false, out var enabled, out _)
            && enabled;
    }

    private async Task<string?> ReadMergeBaseAsync(string repoPath, string left, string right, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath, ["merge-base", left, right],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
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
            var same = key.EndsWith(".renames", StringComparison.Ordinal)
                ? TryParseRenameSwitch(value, allowThreshold: true, allowConflict: false, out var enabled, out var threshold) && enabled && threshold is null
                : key.EndsWith(".renamelimit", StringComparison.Ordinal)
                    && TryParseRenameLimit(value, out var limit) && (limit == 0 || limit >= DefaultRenameLimit);
            if (!same)
            {
                return [];
            }
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["diff-index", "--cached", "--find-renames", $"-l{DefaultRenameLimit}", "--no-rename-empty", "--diff-filter=R", "-z", commit, "--"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // "<modes, shas and status>" NUL "<old path>" NUL "<new path>" NUL
        return result.StandardOutput.Split('\0').Chunk(3).Where(fields => fields.Length == 3).Select(fields => fields[1])
            .ToHashSet(StringComparer.Ordinal);
    }

    private static bool IsOff(string value) => value.ToLowerInvariant() is "false" or "no" or "off" or "0" or "";

    private async Task<RenameSelection> ReadMergeRenameOptionsAsync(string repoPath, CancellationToken cancellationToken)
    {
        var branch = await _runner.RunAsync(
            repoPath, ["symbolic-ref", "--short", "-q", "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (branch.ExitCode != 0)
        {
            return DefaultRenames;
        }

        var settings = await _runner.RunAsync(
            repoPath, ["config", "--get", $"branch.{branch.StandardOutput.Trim()}.mergeoptions"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (settings.ExitCode > 1)
        {
            await RefuseUncheckedAsync(repoPath, "The merge", cancellationToken).ConfigureAwait(false);
            return DefaultRenames;
        }

        return await ParseRenameOptionsAsync(repoPath, settings.StandardOutput, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RenameSelection> ReadRebaseRenameOptionsAsync(string repoPath, CancellationToken cancellationToken)
    {
        var strategyPath = await ReadGitPathAsync(repoPath, "rebase-merge/strategy", cancellationToken).ConfigureAwait(false);
        if (File.Exists(strategyPath))
        {
            var strategy = (await File.ReadAllTextAsync(strategyPath, cancellationToken).ConfigureAwait(false)).Trim();
            if (strategy is not ("ort" or "recursive"))
            {
                await RefuseUnknownSequencerAsync(repoPath, cancellationToken).ConfigureAwait(false);
            }
        }

        var path = await ReadGitPathAsync(repoPath, "rebase-merge/strategy_opts", cancellationToken).ConfigureAwait(false);
        var options = File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false) : string.Empty;
        return await ParseRenameOptionsAsync(repoPath, options, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RenameSelection> ParseRenameOptionsAsync(
        string repoPath, string value, CancellationToken cancellationToken)
    {
        if (!TrySplitRenameOptions(value, out var parts))
        {
            await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
            return DefaultRenames;
        }

        return await ParseRenameOptionsListAsync(repoPath, parts, allowMergeOptions: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RenameSelection> ParseRenameOptionsListAsync(
        string repoPath, IReadOnlyList<string> parts, bool allowMergeOptions, CancellationToken cancellationToken)
    {
        var result = DefaultRenames;
        for (var index = 0; index < parts.Count; index++)
        {
            var option = parts[index];
            if (option is "-X" or "--strategy-option")
            {
                if (++index >= parts.Count)
                {
                    await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
                    break;
                }

                option = parts[index];
            }
            else if (option.StartsWith("-X", StringComparison.Ordinal))
            {
                option = option[2..];
            }
            else if (option.StartsWith("--strategy-option=", StringComparison.Ordinal))
            {
                option = option["--strategy-option=".Length..];
            }

            if (option.StartsWith("find-renames=", StringComparison.Ordinal) || option.StartsWith("rename-threshold=", StringComparison.Ordinal))
            {
                var threshold = option[(option.IndexOf('=') + 1)..];
                if (!IsValidRenameThreshold(threshold))
                {
                    await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
                    continue;
                }

                result = new RenameSelection($"{DefaultRenameOption}={threshold}", Override: true, Enabled: true);
            }
            else if (option == "no-renames")
            {
                result = new RenameSelection(DefaultRenameOption, Override: true, Enabled: false);
            }
            else if (option is "find-renames" or "renames")
            {
                result = new RenameSelection(DefaultRenameOption, Override: true, Enabled: true);
            }
            else if (option is not ("ours" or "theirs")
                && (!allowMergeOptions || option is not ("--no-ff" or "--ff" or "--ff-only" or "--no-edit" or "--edit"
                    or "--commit" or "--no-commit" or "--squash" or "--no-squash" or "--log" or "--no-log" or "--strategy=ort" or "--strategy=recursive"))
                && !(allowMergeOptions && option.StartsWith("--log=", StringComparison.Ordinal)))
            {
                await RefuseUncheckedAsync(repoPath, "The operation", cancellationToken).ConfigureAwait(false);
            }
        }

        return result;
    }

    private static bool TrySplitRenameOptions(string value, out List<string> options)
    {
        options = [];
        var current = new StringBuilder();
        var quote = '\0';
        var hasToken = false;
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (quote != '\0')
            {
                if (character == quote)
                {
                    quote = '\0';
                }
                else if (character == '\\' && quote == '"' && index + 1 < value.Length)
                {
                    current.Append(value[++index]);
                }
                else
                {
                    current.Append(character);
                }

                hasToken = true;
            }
            else if (character is '"' or '\'')
            {
                quote = character;
                hasToken = true;
            }
            else if (character == '\\' && index + 1 < value.Length)
            {
                current.Append(value[++index]);
                hasToken = true;
            }
            else if (char.IsWhiteSpace(character))
            {
                if (hasToken)
                {
                    options.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
            }
            else
            {
                current.Append(character);
                hasToken = true;
            }
        }

        if (quote != '\0')
        {
            return false;
        }

        if (hasToken)
        {
            options.Add(current.ToString());
        }

        return true;
    }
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

        ThrowIfAny(scan.Files);
    }

    private static void ThrowIfAny(IReadOnlyList<string> lost)
    {
        if (lost.Count > 0)
        {
            var more = lost.Count > NamedFiles ? $" and {lost.Count - NamedFiles} more" : string.Empty;
            throw new InvalidOperationException(
                "No files were changed. The operation would overwrite files that are not in git: "
                + $"{string.Join(", ", lost.Take(NamedFiles))}{more}. Move or delete them, then try again.");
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
