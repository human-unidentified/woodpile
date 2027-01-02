using System.Globalization;
using System.Text.Unicode;
using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class MergeOps
{
    private const long MaxConflictMarkerCheckFileSize = 5 * 1024 * 1024;
    private const int BinarySniffLength = 8192;

    private static readonly IReadOnlyDictionary<string, string> NoEditorEnvironment =
        new Dictionary<string, string> { ["GIT_EDITOR"] = "true" };

    private readonly GitRunner _runner;

    public MergeOps(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<GitResult> MergeAsync(
        string repoPath,
        string branchName,
        MergeMode mode = MergeMode.Default,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        await new OverwriteCheck(_runner).ForMergeAsync(repoPath, branchName, cancellationToken).ConfigureAwait(false);
        await new StashLossCheck(_runner).ForMergeAsync(repoPath, branchName, pull: false, cancellationToken).ConfigureAwait(false);
        await new HiddenEditCheck(_runner).ForMergeAsync(repoPath, branchName, cancellationToken).ConfigureAwait(false);
        // A squash merge writes no merge commit, so it runs as configured.
        var encoding = mode == MergeMode.Squash
            ? []
            : await new MergeCommitEncoding(_runner).ForMergeAsync(repoPath, branchName, cancellationToken).ConfigureAwait(false);
        var arguments = new List<string>(encoding) { "merge", "--no-edit" };
        if (mode == MergeMode.NoFastForward)
        {
            arguments.Add("--no-ff");
        }
        else if (mode == MergeMode.Squash)
        {
            arguments.Add("--squash");
        }

        arguments.Add(branchName);
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { ThrowOnError = false },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);

        await MergeExitCheck.ThrowUnlessStartedAsync(_runner, repoPath, arguments, result, MergeExitCheck.MergeOrRebase, allowUnmergedIndex: mode == MergeMode.Squash, CancellationToken.None).ConfigureAwait(false);
        return result;
    }

    public async Task RebaseAsync(
        string repoPath,
        string branchName,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            throw new ArgumentException("Branch name is required.", nameof(branchName));
        }

        await new OverwriteCheck(_runner).ForRebaseAsync(repoPath, branchName, forkPoint: null, cancellationToken).ConfigureAwait(false);
        await new StashLossCheck(_runner).ForRebaseAsync(repoPath, branchName, pull: false, cancellationToken).ConfigureAwait(false);
        await new RewriteOps(_runner)
            .CreateBackupAsync(repoPath, null, cancellationToken)
            .ConfigureAwait(false);
        var arguments = new List<string> { "rebase", branchName };
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { ThrowOnError = false },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            return;
        }

        var state = await new StatusParser(_runner).ReadStateAsync(repoPath, cancellationToken: CancellationToken.None).ConfigureAwait(false);
        if (result.ExitCode == 1 && state == RepoState.Rebasing)
        {
            return;
        }

        throw new GitException(_runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
    }

    public async Task AbortAsync(string repoPath, RepoState state, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        await ThrowIfStateChangedAsync(repoPath, state, cancellationToken).ConfigureAwait(false);
        string[] arguments = state switch
        {
            RepoState.Rebasing => ["rebase", "--abort"],
            RepoState.ApplyingPatches => ["am", "--abort"],
            RepoState.CherryPicking => ["cherry-pick", "--abort"],
            RepoState.Reverting => ["revert", "--abort"],
            RepoState.Merging => ["merge", "--abort"],
            RepoState.Clean when await HasSquashMessageAsync(repoPath, cancellationToken).ConfigureAwait(false) => ["reset", "--merge"],
            // Without MERGE_HEAD or SQUASH_MSG the conflicts come from somewhere else (stash pop, bisect).
            // reset --merge would drop their staged changes, so refuse instead of guessing.
            _ => throw new InvalidOperationException("There is no merge, rebase, am, cherry-pick or revert to abort."),
        };
        await new OverwriteCheck(_runner).ForAbortAsync(repoPath, state, cancellationToken).ConfigureAwait(false);
        if (state == RepoState.Merging)
        {
            await new OverwriteCheck(_runner).ForMergeAutostashAsync(repoPath, abort: true, cancellationToken).ConfigureAwait(false);
        }
        await new HiddenEditCheck(_runner).ForAbortAsync(repoPath, state, cancellationToken).ConfigureAwait(false);
        await _runner.RunAsync(repoPath, arguments, cancellationToken: cancellationToken, onOutput: onOutput).ConfigureAwait(false);

        // Git exits with 0 also when it cannot delete the state file, and a later commit would record the unfinished operation.
        if (state != RepoState.Clean
            && await new StatusParser(_runner).ReadStateAsync(repoPath, cancellationToken: CancellationToken.None).ConfigureAwait(false) == state)
        {
            throw new InvalidOperationException("Git could not finish the abort. Try again.");
        }
    }

    public async Task SkipAsync(string repoPath, RepoState state, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        await ThrowIfStateChangedAsync(repoPath, state, cancellationToken).ConfigureAwait(false);
        string[] arguments = state switch
        {
            RepoState.Rebasing => ["rebase", "--skip"],
            RepoState.ApplyingPatches => ["am", "--skip"],
            RepoState.CherryPicking => ["cherry-pick", "--skip"],
            RepoState.Reverting => ["revert", "--skip"],
            _ => throw new InvalidOperationException("Only a rebase, am, a cherry-pick or a revert can skip a commit."),
        };
        await new OverwriteCheck(_runner).ForSkipAsync(repoPath, state, cancellationToken).ConfigureAwait(false);
        await new HiddenEditCheck(_runner).ForSkipAsync(repoPath, state, cancellationToken).ConfigureAwait(false);
        if (state == RepoState.Rebasing)
        {
            var gitDir = await ReadGitDirAsync(repoPath, cancellationToken).ConfigureAwait(false);
            if (StoppedMessage.FindMessageOfLastFixup(gitDir) is { } message)
            {
                await SkipLastFixupAsync(repoPath, gitDir, message, onOutput, cancellationToken).ConfigureAwait(false);
                return;
            }

            await KeepStoppedGroupApartAsync(repoPath, gitDir, cancellationToken).ConfigureAwait(false);
        }

        if (state == RepoState.Rebasing)
        {
            await RunRebaseStepAsync(repoPath, arguments, onOutput, cancellationToken).ConfigureAwait(false);
            return;
        }

        await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { AdditionalEnvironment = NoEditorEnvironment },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    // git ends with an error also when the step is done and a later commit conflicts.
    private async Task RunRebaseStepAsync(string repoPath, string[] arguments, Action<string>? onOutput, CancellationToken cancellationToken)
    {
        var gitDir = await ReadGitDirAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var before = ReadRebaseStep(gitDir);
        try
        {
            await _runner.RunAsync(
                repoPath,
                arguments,
                new GitOptions { AdditionalEnvironment = NoEditorEnvironment },
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
        }
        catch (GitException) when (ReadRebaseStep(gitDir) > before)
        {
            var unmerged = await _runner.RunAsync(
                repoPath, ["ls-files", "--unmerged"], new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (unmerged.StandardOutput.Length == 0)
            {
                throw;
            }
        }
    }

    /// <returns>The number of the todo line at which the rebase stands, or 0.</returns>
    private static int ReadRebaseStep(string gitDir)
    {
        var path = Path.Combine(gitDir, "rebase-merge", "msgnum");
        return File.Exists(path) && int.TryParse(File.ReadAllText(path), CultureInfo.InvariantCulture, out var step) ? step : 0;
    }

    private async Task SkipLastFixupAsync(string repoPath, string gitDir, string message, Action<string>? onOutput, CancellationToken cancellationToken)
    {
        await _runner.RunAsync(repoPath, ["reset", "--merge"], cancellationToken: cancellationToken, onOutput: onOutput).ConfigureAwait(false);
        await _runner.RunAsync(
            repoPath,
            ["commit", "--amend", "--allow-empty", "--cleanup=verbatim", "-F", message],
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
        StoppedMessage.EndFixupChain(gitDir);
        var arguments = await StoppedMessage.PrepareRebaseAsync(gitDir, cancellationToken).ConfigureAwait(false);
        await RunRebaseStepAsync(repoPath, [.. arguments, "rebase", "--continue"], onOutput, cancellationToken).ConfigureAwait(false);
    }

    private async Task KeepStoppedGroupApartAsync(string repoPath, string gitDir, CancellationToken cancellationToken)
    {
        if (RebaseTodoWriter.FindStoppedGroupStart(gitDir) is not { } start)
        {
            return;
        }

        var commits = await _runner.RunAsync(
            repoPath, ["rev-parse", "HEAD", start], new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
        // They differ when the user committed the stopped commit by hand.
        if (commits.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var head, var before] && head == before)
        {
            RebaseTodoWriter.StartGroupWithNextCommit(gitDir);
        }
    }

    private async Task<bool> HasNoChangesAsync(string repoPath, string[] range, CancellationToken cancellationToken) =>
        (await _runner.RunAsync(
            repoPath,
            ["diff", "--quiet", "--ignore-submodules", .. range, "--"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false)).ExitCode == 0;

    private async Task<string> ReadGitDirAsync(string repoPath, CancellationToken cancellationToken) =>
        (await _runner.RunAsync(repoPath, ["rev-parse", "--absolute-git-dir"], cancellationToken: cancellationToken).ConfigureAwait(false))
            .StandardOutput.Trim();

    // The view can be older than the repository: the merge can end, or a rebase can start, in another program.
    private async Task ThrowIfStateChangedAsync(string repoPath, RepoState shown, CancellationToken cancellationToken)
    {
        if (await new StatusParser(_runner).ReadStateAsync(repoPath, cancellationToken: cancellationToken).ConfigureAwait(false) != shown)
        {
            throw new InvalidOperationException("The repository changed in another program. Check its state, then try again.");
        }
    }

    /// <param name="message">For a merge: the commit message to use. Null or blank keeps the message that git prepared.</param>
    public async Task ContinueAsync(
        string repoPath,
        RepoState state,
        Action<string>? onOutput = null,
        string? message = null,
        CancellationToken cancellationToken = default)
    {
        await ThrowIfStateChangedAsync(repoPath, state, cancellationToken).ConfigureAwait(false);
        if (state == RepoState.Rebasing)
        {
            await new OverwriteCheck(_runner).ForRebaseContinueAsync(repoPath, cancellationToken).ConfigureAwait(false);
            var gitDir = await ReadGitDirAsync(repoPath, cancellationToken).ConfigureAwait(false);
            // git drops the stopped commit when its conflicts were resolved to no changes.
            if (await HasNoChangesAsync(repoPath, ["--cached", "HEAD"], cancellationToken).ConfigureAwait(false)
                && await HasNoChangesAsync(repoPath, [], cancellationToken).ConfigureAwait(false))
            {
                await KeepStoppedGroupApartAsync(repoPath, gitDir, cancellationToken).ConfigureAwait(false);
            }

            var arguments = await StoppedMessage.PrepareRebaseAsync(gitDir, cancellationToken).ConfigureAwait(false);
            await RunRebaseStepAsync(repoPath, [.. arguments, "rebase", "--continue"], onOutput, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (state == RepoState.ApplyingPatches)
        {
            await ThrowIfNothingStagedAsync(repoPath, "patch", cancellationToken).ConfigureAwait(false);
            await new OverwriteCheck(_runner).ForAmContinueAsync(repoPath, cancellationToken).ConfigureAwait(false);
            await _runner.RunAsync(
                repoPath,
                ["am", "--continue"],
                new GitOptions { AdditionalEnvironment = NoEditorEnvironment },
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
            return;
        }

        if (state == RepoState.CherryPicking)
        {
            await ThrowIfNothingStagedAsync(repoPath, "cherry-pick", cancellationToken).ConfigureAwait(false);
            await new OverwriteCheck(_runner).ForSequencerContinueAsync(repoPath, state, cancellationToken).ConfigureAwait(false);
            var arguments = await StoppedMessage
                .PrepareSequencerAsync(await ReadGitDirAsync(repoPath, cancellationToken).ConfigureAwait(false), cancellationToken)
                .ConfigureAwait(false);
            await _runner.RunAsync(
                repoPath,
                [.. arguments, "cherry-pick", "--continue"],
                new GitOptions { AdditionalEnvironment = NoEditorEnvironment },
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
            return;
        }

        if (state == RepoState.Reverting)
        {
            await ThrowIfNothingStagedAsync(repoPath, "revert", cancellationToken).ConfigureAwait(false);
            await new OverwriteCheck(_runner).ForSequencerContinueAsync(repoPath, state, cancellationToken).ConfigureAwait(false);
            var arguments = await StoppedMessage
                .PrepareSequencerAsync(await ReadGitDirAsync(repoPath, cancellationToken).ConfigureAwait(false), cancellationToken)
                .ConfigureAwait(false);
            await _runner.RunAsync(
                repoPath,
                [.. arguments, "revert", "--continue"],
                new GitOptions { AdditionalEnvironment = NoEditorEnvironment },
                cancellationToken: cancellationToken,
                onOutput: onOutput).ConfigureAwait(false);
            return;
        }

        var hasMessage = !string.IsNullOrWhiteSpace(message);
        var keepPrepared = false;
        if (hasMessage)
        {
            var stored = await new StoredMessageReader(_runner)
                .ReadForNewCommitAsync(repoPath, message!, cancellationToken)
                .ConfigureAwait(false);
            if (CommitMessageRules.BlockedReason(stored, message!) is { } reason)
            {
                throw new InvalidOperationException(reason);
            }

            keepPrepared = stored is not null && CommitMessageRules.IsUnchanged(stored, message!);
            hasMessage = !keepPrepared;
        }

        var (encoding, strip) = !hasMessage && state == RepoState.Merging
            ? await new MergeCommitEncoding(_runner).ForContinueAsync(repoPath, cancellationToken).ConfigureAwait(false)
            : ([], false);
        if (state == RepoState.Merging)
        {
            await new OverwriteCheck(_runner).ForMergeAutostashAsync(repoPath, abort: false, cancellationToken).ConfigureAwait(false);
        }
        await _runner.RunAsync(
            repoPath,
            hasMessage ? ["-c", "i18n.commitEncoding=UTF-8", "commit", "-F", "-"]
                : keepPrepared || strip ? [.. encoding, "commit", "--no-edit", "--cleanup=strip"]
                : [.. encoding, "commit", "--no-edit"],
            new GitOptions
            {
                AdditionalEnvironment = NoEditorEnvironment,
                StandardInput = hasMessage ? message : null,
            },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the message that git prepared for the next commit: MERGE_MSG, or SQUASH_MSG after a squash merge.
    /// git's comment lines are removed. Returns null when there is no message.
    /// </summary>
    public static async Task<string?> ReadPendingMessageAsync(string gitDir, CancellationToken cancellationToken = default) =>
        (await ReadPendingAsync(gitDir, cancellationToken).ConfigureAwait(false))?.Text;

    internal static async Task<(string Text, bool IsUtf8)?> ReadPendingAsync(string gitDir, CancellationToken cancellationToken)
    {
        foreach (var name in new[] { "MERGE_MSG", "SQUASH_MSG" })
        {
            var path = Path.Combine(gitDir, name);
            if (!File.Exists(path))
            {
                continue;
            }

            var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
            // In a rebase, cherry-pick or revert, the "#" lines are from the original commit.
            var isMerge = File.Exists(Path.Combine(gitDir, "MERGE_HEAD")) && !Directory.Exists(Path.Combine(gitDir, "rebase-merge"));
            if (!isMerge)
            {
                text = StoppedMessage.RemoveConflictBlock(text);
            }

            if (isMerge || StoppedMessage.IsCombination(text))
            {
                text = string.Join('\n', text.Split('\n').Where(line => !line.StartsWith('#')));
            }

            var message = text.Trim();
            if (message.Length > 0)
            {
                return (message, IsUtf8Message(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false)));
            }
        }

        return null;
    }

    private static bool IsUtf8Message(ReadOnlySpan<byte> file)
    {
        foreach (var range in file.Split((byte)'\n'))
        {
            var line = file[range];
            if (!line.StartsWith((byte)'#') && !Utf8.IsValid(line))
            {
                return false;
            }
        }

        return true;
    }

    private async Task<bool> HasSquashMessageAsync(string repoPath, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(repoPath, ["rev-parse", "--git-path", "SQUASH_MSG"], cancellationToken: cancellationToken).ConfigureAwait(false);
        return File.Exists(Path.GetFullPath(result.StandardOutput.Trim(), repoPath));
    }

    private async Task ThrowIfNothingStagedAsync(string repoPath, string operation, CancellationToken cancellationToken)
    {
        var staged = await _runner.RunAsync(
            repoPath,
            ["diff", "--cached", "--quiet"],
            new GitOptions { ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (staged.ExitCode == 0)
        {
            throw new InvalidOperationException($"The {operation} is empty. Use Skip to drop it.");
        }
    }

    /// <exception cref="InvalidOperationException">The path is not in conflict.</exception>
    public async Task<ConflictSides> ReadConflictSidesAsync(string repoPath, string path, CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["ls-files", "--unmerged", "-z", "--", path],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (result.StandardOutput.Length == 0)
        {
            throw new InvalidOperationException($"\"{path}\" is not in conflict any more, so nothing was done.");
        }

        var hasOurs = false;
        var hasTheirs = false;
        foreach (var entry in result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = entry.IndexOf('\t');
            var fields = (tab < 0 ? entry : entry[..tab]).Split(' ');
            if (fields.Length < 3)
            {
                continue;
            }

            hasOurs |= fields[2] == "2";
            hasTheirs |= fields[2] == "3";
        }

        return new ConflictSides(hasOurs, hasTheirs);
    }

    public Task TakeOursAsync(string repoPath, string path, CancellationToken cancellationToken = default) =>
        TakeSideAsync(repoPath, path, "--ours", cancellationToken);

    public Task TakeTheirsAsync(string repoPath, string path, CancellationToken cancellationToken = default) =>
        TakeSideAsync(repoPath, path, "--theirs", cancellationToken);

    // A side that deleted the file has no index entry to check out: taking that side means deleting the file.
    private async Task TakeSideAsync(string repoPath, string path, string side, CancellationToken cancellationToken)
    {
        var sides = await ReadConflictSidesAsync(repoPath, path, cancellationToken).ConfigureAwait(false);
        var sideExists = side == "--ours" ? sides.HasOurs : sides.HasTheirs;
        if (!sideExists)
        {
            await _runner.RunAsync(repoPath, ["rm", "--quiet", "--", path], cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }

        await _runner.RunAsync(repoPath, ["checkout", side, "--", path], cancellationToken: cancellationToken).ConfigureAwait(false);
        await _runner.RunAsync(repoPath, ["add", "--", path], cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkResolvedAsync(
        string repoPath,
        string path,
        bool allowConflictMarkers = false,
        CancellationToken cancellationToken = default)
    {
        if (!allowConflictMarkers && await HasConflictMarkersAsync(repoPath, path, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("File still contains conflict markers. Resolve them first.");
        }

        await _runner.RunAsync(repoPath, ["add", "--", path], cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // Restores the unmerged index entries from the resolve-undo data. The file in the work tree stays as it is.
    public async Task MarkUnresolvedAsync(string repoPath, string path, CancellationToken cancellationToken = default)
    {
        await _runner.RunAsync(repoPath, ["update-index", "--unresolve", "--", path], cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> ReadFilesWithConflictMarkersAsync(
        string repoPath,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        var files = new List<string>();
        foreach (var path in paths)
        {
            if (await HasConflictMarkersAsync(repoPath, path, cancellationToken).ConfigureAwait(false))
            {
                files.Add(path);
            }
        }

        return files;
    }

    public async Task<bool> HasConflictMarkersAsync(string repoPath, string path, CancellationToken cancellationToken = default)
    {
        var fullPath = Path.Combine(repoPath, path);
        if (!File.Exists(fullPath))
        {
            return false;
        }

        var info = new FileInfo(fullPath);
        if (info.Length > MaxConflictMarkerCheckFileSize)
        {
            return false;
        }

        await using var stream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var sniff = new byte[BinarySniffLength];
        var sniffed = await stream.ReadAsync(sniff.AsMemory(0, sniff.Length), cancellationToken).ConfigureAwait(false);
        if (Array.IndexOf(sniff, (byte)0, 0, sniffed) >= 0)
        {
            return false;
        }

        stream.Position = 0;
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
        var sawStart = false;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (!sawStart)
            {
                if (line.StartsWith("<<<<<<< ", StringComparison.Ordinal))
                {
                    sawStart = true;
                }
            }
            else if (line.StartsWith(">>>>>>> ", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public async Task CherryPickAsync(string repoPath, string sha, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        await new OverwriteCheck(_runner).ForCherryPickAsync(repoPath, sha, cancellationToken).ConfigureAwait(false);
        await RunSequencerCommandAsync(repoPath, ["cherry-pick", "--no-edit", sha], RepoState.CherryPicking, onOutput, cancellationToken).ConfigureAwait(false);
    }

    public async Task RevertAsync(string repoPath, string sha, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        await new OverwriteCheck(_runner).ForRevertAsync(repoPath, sha, cancellationToken).ConfigureAwait(false);
        await RunSequencerCommandAsync(repoPath, ["revert", "--no-edit", sha], RepoState.Reverting, onOutput, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunSequencerCommandAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        RepoState startedState,
        Action<string>? onOutput,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { ThrowOnError = false, AdditionalEnvironment = NoEditorEnvironment },
            cancellationToken: cancellationToken,
            onOutput: onOutput).ConfigureAwait(false);
        await MergeExitCheck.ThrowUnlessStartedAsync(_runner, repoPath, arguments, result, [startedState], allowUnmergedIndex: false, CancellationToken.None).ConfigureAwait(false);
    }

    internal async Task ApplyResetAsync(string repoPath, string sha, ResetMode mode, CancellationToken cancellationToken)
    {
        var flag = mode switch
        {
            ResetMode.Soft => "--soft",
            ResetMode.Hard => "--hard",
            _ => "--mixed",
        };
        await _runner.RunAsync(repoPath, ["reset", flag, sha], cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task CheckoutDetachedAsync(string repoPath, string sha, CancellationToken cancellationToken = default)
    {
        await new OverwriteCheck(_runner).ForSwitchAsync(repoPath, sha, cancellationToken).ConfigureAwait(false);
        await _runner.RunAsync(repoPath, ["switch", "--no-overwrite-ignore", "--detach", sha], cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
