using System.Runtime.CompilerServices;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class BranchCompareOps
{
    private readonly GitRunner _runner;
    private readonly DiffParser _diffParser;

    public BranchCompareOps(GitRunner runner)
    {
        _runner = runner;
        _diffParser = new DiffParser(runner);
    }

    public async Task<string> ResolveCommitAsync(
        string repoPath,
        string revision,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(revision))
        {
            throw new ArgumentException("Revision is required.", nameof(revision));
        }

        var arguments = new[] { "rev-parse", "--verify", "--end-of-options", $"{revision}^{{commit}}" };
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var sha = result.StandardOutput.Trim();
        if (sha.Length == 0)
        {
            throw new InvalidOperationException($"Git did not return a commit for '{revision}'.");
        }

        return sha;
    }

    public async Task<string> ResolveBranchCommitAsync(
        string repoPath,
        string reference,
        CancellationToken cancellationToken = default)
    {
        if (!reference.StartsWith("refs/heads/", StringComparison.Ordinal)
            && !reference.StartsWith("refs/remotes/", StringComparison.Ordinal))
        {
            throw new ArgumentException("A full local or remote branch ref is required.", nameof(reference));
        }

        var oid = await new RefParser(_runner).TryReadRefOidAsync(repoPath, reference, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Branch '{reference}' no longer resolves to a commit.");
        return await ResolveCommitAsync(repoPath, oid, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> ReadMergeBaseAsync(
        string repoPath,
        string currentSha,
        string selectedSha,
        CancellationToken cancellationToken = default)
    {
        var arguments = new[] { "merge-base", currentSha, selectedSha };
        var result = await _runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 1)
        {
            return null;
        }

        if (result.ExitCode != 0)
        {
            throw new GitException(_runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
        }

        return result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .FirstOrDefault();
    }

    public async IAsyncEnumerable<BranchCompareCommit> ReadCommitsAsync(
        string repoPath,
        string currentSha,
        string selectedSha,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var sides = await ReadSidesAsync(repoPath, currentSha, selectedSha, cancellationToken).ConfigureAwait(false);
        var arguments = new List<string>
        {
            "log",
            "--no-show-signature",
            "--encoding=UTF-8",
            "--left-right",
            "--cherry-mark",
            "--date-order",
            "-z",
            "--format=%m%x1f%H%x1f%P%x1f%an%x1f%ae%x1f%at%x1f%s",
            $"{currentSha}...{selectedSha}",
            "--",
        };
        var options = new GitOptions { BackgroundRead = true };
        await foreach (var record in _runner.StreamAsync(repoPath, arguments, '\0', options, cancellationToken).ConfigureAwait(false))
        {
            if (record.Length == 0)
            {
                continue;
            }

            var (marker, commit) = BranchCompareParser.ParseRecord(record);
            var equivalent = marker == BranchCompareMarker.Equivalent;
            var side = marker switch
            {
                BranchCompareMarker.Left => BranchCompareSide.Current,
                BranchCompareMarker.Right => BranchCompareSide.Selected,
                _ => sides.TryGetValue(commit.Sha, out var knownSide)
                    ? knownSide
                    : throw new InvalidOperationException($"Git did not report the side of commit '{commit.Sha}'."),
            };
            yield return new BranchCompareCommit(commit, side, equivalent);
        }
    }

    public Task<IReadOnlyList<FileChange>> ReadFileChangesAsync(
        string repoPath,
        string mergeBaseSha,
        string selectedSha,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadComparisonFileChangesAsync(repoPath, mergeBaseSha, selectedSha, cancellationToken);

    public Task<BoundedDiffResult> ReadFileDiffAsync(
        string repoPath,
        string mergeBaseSha,
        string selectedSha,
        string path,
        string? oldPath,
        DiffWhitespace whitespace,
        PatchReadBudget budget,
        CancellationToken cancellationToken = default) =>
        ReadFileDiffAsync(
            repoPath,
            mergeBaseSha,
            selectedSha,
            path,
            oldPath,
            detectRenames: true,
            whitespace,
            budget,
            cancellationToken);

    public Task<BoundedDiffResult> ReadFileDiffAsync(
        string repoPath,
        string mergeBaseSha,
        string selectedSha,
        string path,
        string? oldPath,
        FileChangeStatus status,
        DiffWhitespace whitespace,
        PatchReadBudget budget,
        CancellationToken cancellationToken = default) =>
        ReadFileDiffAsync(
            repoPath,
            mergeBaseSha,
            selectedSha,
            path,
            oldPath,
            detectRenames: status is FileChangeStatus.Renamed or FileChangeStatus.Copied,
            whitespace,
            budget,
            cancellationToken);

    public Task<BoundedDiffResult> ReadFileDiffAsync(
        string repoPath,
        string mergeBaseSha,
        string selectedSha,
        FileChange change,
        DiffWhitespace whitespace,
        PatchReadBudget budget,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(budget);
        if (change.Status is not (FileChangeStatus.Renamed or FileChangeStatus.Copied))
        {
            return _diffParser.ReadComparisonDiffBoundedAsync(
                repoPath,
                mergeBaseSha,
                selectedSha,
                budget,
                change.Path,
                change.OldPath,
                whitespace,
                detectRenames: false,
                cancellationToken);
        }

        var oldPath = change.OldPath ?? change.Path;
        if (!string.IsNullOrEmpty(change.OldOid) && !string.IsNullOrEmpty(change.NewOid))
        {
            return _diffParser.ReadRenameDiffBoundedAsync(
                repoPath,
                mergeBaseSha,
                selectedSha,
                change,
                whitespace,
                budget,
                cancellationToken);
        }

        return _diffParser.ReadComparisonDiffBoundedAsync(
            repoPath,
            mergeBaseSha,
            selectedSha,
            budget,
            change.Path,
            oldPath,
            whitespace,
            detectRenames: true,
            cancellationToken);
    }

    private Task<BoundedDiffResult> ReadFileDiffAsync(
        string repoPath,
        string mergeBaseSha,
        string selectedSha,
        string path,
        string? oldPath,
        bool detectRenames,
        DiffWhitespace whitespace,
        PatchReadBudget budget,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(budget);
        return _diffParser.ReadComparisonDiffBoundedAsync(
            repoPath,
            mergeBaseSha,
            selectedSha,
            budget,
            path,
            oldPath,
            whitespace,
            detectRenames,
            cancellationToken);
    }

    private async Task<Dictionary<string, BranchCompareSide>> ReadSidesAsync(
        string repoPath,
        string currentSha,
        string selectedSha,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "log",
            "--no-show-signature",
            "--encoding=UTF-8",
            "--left-right",
            "--date-order",
            "-z",
            "--format=%m%x1f%H",
            $"{currentSha}...{selectedSha}",
            "--",
        };
        var sides = new Dictionary<string, BranchCompareSide>(StringComparer.Ordinal);
        var options = new GitOptions { BackgroundRead = true };
        await foreach (var record in _runner.StreamAsync(repoPath, arguments, '\0', options, cancellationToken).ConfigureAwait(false))
        {
            if (record.Length == 0)
            {
                continue;
            }

            if (record.Length < 3 || record[1] != '\x1f')
            {
                throw new FormatException("Invalid branch comparison side record: expected a marker and a commit id.");
            }

            var side = record[0] switch
            {
                '<' => BranchCompareSide.Current,
                '>' => BranchCompareSide.Selected,
                _ => throw new FormatException($"Invalid branch comparison marker: '{record[0]}'."),
            };
            sides[record[2..]] = side;
        }

        return sides;
    }
}
