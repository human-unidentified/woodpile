using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Stages, unstages and discards parts of one file, as the user saw them in <c>shown</c>.
/// Each method returns false and changes nothing when git shows another diff now.
/// </summary>
public sealed class PartialChangeOps
{
    public const string NewFileDiscardReason = "This file is new. Use Delete, which moves it to the Recycle Bin.";

    public const string HiddenChangesReason =
        "Some changes are hidden. Turn off the ignore options of the diff to stage or discard lines.";

    public const string LinkLinesReason = "This file is a symbolic link. Stage or discard the whole file.";

    public const string TypeChangeReason = "The file type changed. Stage or discard the whole file.";

    public const string TooLargeReason = "This diff is not read in full. Stage or discard the whole file.";

    private readonly GitRunner _runner;
    private readonly RewriteOps _backups;

    public PartialChangeOps(GitRunner runner, RewriteOps? backups = null)
    {
        _runner = runner;
        _backups = backups ?? new RewriteOps(runner);
    }

    public async Task<bool> ApplyToIndexAsync(
        string repoPath,
        DiffFile shown,
        IReadOnlyList<(int HunkIndex, IReadOnlySet<int> LineIndexes)> groups,
        bool unstage,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfChangesAreHidden(shown);
        if (!await IsCurrentAsync(repoPath, shown, staged: unstage, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var patch = PatchBuilder.Build(shown, groups, unstage);
        await new IndexOps(_runner).ApplyPatchToIndexAsync(repoPath, patch, unstage, onOutput, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> DiscardAsync(
        string repoPath,
        DiffFile shown,
        IReadOnlyList<(int HunkIndex, IReadOnlySet<int> LineIndexes)> groups,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfChangesAreHidden(shown);

        // Only "git add -N" gives a new file in the worktree diff. git has no content of it, so a discard is final.
        if (shown.IsNewFile)
        {
            throw new InvalidOperationException(NewFileDiscardReason);
        }

        // The newer diff matters even when git apply would accept the patch: it moves a hunk to any place
        // with the same lines, and that place can hold an edit that the user did not confirm.
        if (!await IsCurrentAsync(repoPath, shown, staged: false, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var path = shown.NewPath.Length > 0 ? shown.NewPath : shown.OldPath;
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await _backups.CreateDiscardBackupAsync(repoPath, [path], cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new DiscardException(
                $"Nothing was discarded. The edits in '{path}' could not be backed up first.\n{DiscardSteps.Reason(exception)}",
                exception);
        }

        var patch = PatchBuilder.Build(shown, groups, reverse: true);
        await WorktreeFileCopy.ProtectAsync(
            _runner,
            repoPath,
            path,
            () => new IndexOps(_runner).ApplyPatchToWorktreeAsync(repoPath, patch, reverse: true, onOutput, CancellationToken.None),
            cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static void ThrowIfChangesAreHidden(DiffFile shown)
    {
        if (shown.IgnoresWhitespace)
        {
            throw new InvalidOperationException(HiddenChangesReason);
        }
    }

    private async Task<bool> IsCurrentAsync(string repoPath, DiffFile shown, bool staged, CancellationToken cancellationToken)
    {
        var path = shown.NewPath.Length > 0 ? shown.NewPath : shown.OldPath;
        var files = await new DiffParser(_runner)
            .ReadWorkingDiffAsync(repoPath, path, staged, shown.OldPath, DiffWhitespace.Exact, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return DiffChoice.ForPath(files, path)?.HasSameContent(shown) == true;
    }
}
