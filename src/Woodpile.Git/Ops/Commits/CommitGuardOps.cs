using System.Globalization;
using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Checks the staged content before a commit. It only reads.</summary>
public sealed class CommitGuardOps(GitRunner runner)
{
    private const int BatchFiles = 200;
    private const long BatchBytes = 16 * 1024 * 1024;

    internal long LargeFileBytes { get; init; } = 10 * 1024 * 1024;

    /// <summary>A larger file is not read, so no text rule sees it.</summary>
    internal int MaxReadBytes { get; init; } = 2 * 1024 * 1024;

    internal long MaxTotalBytes { get; init; } = 64 * 1024 * 1024;

    internal int MaxFiles { get; init; } = 5000;

    internal int MaxFindings { get; init; } = 200;

    internal TimeSpan TimeLimit { get; init; } = runner.CheckLimit ?? TimeSpan.FromSeconds(10);

    /// <summary>The staged new and changed files as git prints them. An equal text means an equal content.</summary>
    public Task<string> ReadStagedAsync(string repoPath, CancellationToken cancellationToken = default) =>
        DiffIndexAsync(repoPath, revision: null, cancellationToken);

    /// <returns><see cref="CommitGuardReport.Failed"/> when git cannot read the staged content.</returns>
    public async Task<CommitGuardReport> ScanAsync(
        string repoPath,
        IReadOnlySet<string> allowed,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var staged = await ReadStagedAsync(repoPath, cancellationToken).ConfigureAwait(false);
            var files = RawDiffParser.ParseFiles(staged);
            if (files.Count > 0 && await HasMergeHeadAsync(repoPath, cancellationToken).ConfigureAwait(false))
            {
                // A file that a merge takes over unchanged is already in the history of the other branch.
                var merged = await DiffIndexAsync(repoPath, "MERGE_HEAD", cancellationToken).ConfigureAwait(false);
                var own = RawDiffParser.ParseFiles(merged).Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
                files = files.Where(file => own.Contains(file.Path)).ToList();
            }

            var findings = new List<CommitGuardFinding>();
            var noNameFinding = new HashSet<string>(StringComparer.Ordinal);
            var skipped = await ReadContentsAsync(repoPath, files, allowed, findings, noNameFinding, cancellationToken).ConfigureAwait(false);
            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (CommitGuardRules.IsEnvFile(file.Path))
                {
                    findings.Add(FileFinding(CommitGuardRules.EnvFile, file));
                }
                else if (CommitGuardRules.IsKeyFile(file.Path) && !noNameFinding.Contains(file.Path))
                {
                    findings.Add(FileFinding(CommitGuardRules.KeyFile, file));
                }
            }

            var shown = findings
                .Where(finding => !allowed.Contains(finding.Fingerprint))
                .OrderBy(finding => finding.Path, StringComparer.Ordinal)
                .ThenBy(finding => finding.Line)
                .Take(MaxFindings)
                .ToList();
            return new CommitGuardReport(shown, staged, skipped);
        }
        catch (Exception exception) when (exception is GitException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return CommitGuardReport.Failed;
        }
    }

    /// <summary>Adds the findings of the sizes and of the texts.</summary>
    /// <param name="noNameFinding">Gets the files that need no finding for their name.</param>
    /// <returns>The number of files that the limits left out.</returns>
    private async Task<int> ReadContentsAsync(
        string repoPath,
        IReadOnlyList<StagedFile> files,
        IReadOnlySet<string> allowed,
        List<CommitGuardFinding> findings,
        HashSet<string> noNameFinding,
        CancellationToken cancellationToken)
    {
        var left = files.Count;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeLimit);
        if (TimeLimit == TimeSpan.Zero)
        {
            // CancelAfter cancels from a timer, so a fast check could still finish.
            await budget.CancelAsync().ConfigureAwait(false);
        }

        try
        {
            var blobs = new BlobReader(runner);
            var checkedFiles = files.Take(MaxFiles).ToList();
            var sizes = await blobs.ReadSizesAsync(repoPath, checkedFiles.Select(file => file.NewId).ToList(), budget.Token).ConfigureAwait(false);

            var toRead = new List<(StagedFile File, long Size)>();
            long total = 0;
            for (var i = 0; i < checkedFiles.Count; i++)
            {
                if (sizes[i] is not { } size)
                {
                    continue;
                }

                if (size > LargeFileBytes)
                {
                    findings.Add(LargeFinding(checkedFiles[i], size));
                }

                if (size > MaxReadBytes)
                {
                    left--;
                }
                else if (total + size <= MaxTotalBytes)
                {
                    total += size;
                    toRead.Add((checkedFiles[i], size));
                }
            }

            for (var start = 0; start < toRead.Count;)
            {
                var end = start;
                long bytes = 0;
                while (end < toRead.Count && end - start < BatchFiles && (end == start || bytes + toRead[end].Size <= BatchBytes))
                {
                    bytes += toRead[end++].Size;
                }

                var batch = toRead.GetRange(start, end - start);
                var contents = await blobs.ReadAsync(repoPath, batch.Select(item => item.File.NewId).ToList(), MaxReadBytes, cancellationToken: budget.Token).ConfigureAwait(false);
                for (var i = 0; i < batch.Count; i++)
                {
                    budget.Token.ThrowIfCancellationRequested();
                    if (contents[i].Content is { } content && !BinarySniffer.HasNul(content))
                    {
                        await CheckTextAsync(repoPath, batch[i].File, Encoding.UTF8.GetString(content), allowed, findings, noNameFinding, budget.Token).ConfigureAwait(false);
                    }

                    left--;
                }

                start = end;
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or GitException or IOException
            && budget.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // The time is over. The findings so far stay.
        }

        return left;
    }

    private async Task CheckTextAsync(
        string repoPath,
        StagedFile file,
        string text,
        IReadOnlySet<string> allowed,
        List<CommitGuardFinding> findings,
        HashSet<string> noNameFinding,
        CancellationToken cancellationToken)
    {
        if (CommitGuardRules.IsPublicPem(text))
        {
            noNameFinding.Add(file.Path);
        }

        if (!CommitGuardRules.FindSecrets(text, cancellationToken: cancellationToken).Any())
        {
            return;
        }

        var oldText = string.Empty;
        if (file.OldId is { } oldId)
        {
            var old = await new BlobReader(runner).ReadAsync(repoPath, [oldId], MaxReadBytes, cancellationToken: cancellationToken).ConfigureAwait(false);
            oldText = old[0].Content is { } content ? Encoding.UTF8.GetString(content) : string.Empty;
        }

        foreach (var match in CommitGuardRules.FindSecrets(text, IsKnown, cancellationToken))
        {
            var isBlock = match.RuleId is CommitGuardRules.PrivateKey or CommitGuardRules.Certificate;
            if (isBlock)
            {
                noNameFinding.Add(file.Path);
            }

            findings.Add(new CommitGuardFinding(
                match.RuleId,
                CommitGuardRules.Title(match.RuleId),
                file.Path,
                match.Line,
                isBlock ? string.Empty : CommitGuardRules.Mask(match.Value),
                CommitGuardRules.Fingerprint(match.RuleId, file.Path, match.Value)));
        }

        bool IsKnown(CommitGuardMatch match)
        {
            if (allowed.Contains(CommitGuardRules.Fingerprint(match.RuleId, file.Path, match.Value)))
            {
                if (match.RuleId is CommitGuardRules.PrivateKey or CommitGuardRules.Certificate)
                {
                    noNameFinding.Add(file.Path);
                }

                return true;
            }

            // A secret that the old version already has is in the history. The commit does not add it.
            return oldText.Contains(match.Value, StringComparison.Ordinal);
        }
    }

    private static CommitGuardFinding FileFinding(string ruleId, StagedFile file, string preview = "") =>
        new(ruleId, CommitGuardRules.Title(ruleId), file.Path, null, preview, CommitGuardRules.Fingerprint(ruleId, file.Path, file.NewId));

    private static CommitGuardFinding LargeFinding(StagedFile file, long size) =>
        FileFinding(CommitGuardRules.LargeFile, file, string.Create(CultureInfo.InvariantCulture, $"{size / (1024d * 1024d):0.0} MB"));

    // With no revision, git compares with HEAD, or with the empty tree before the first commit.
    private async Task<string> DiffIndexAsync(string repoPath, string? revision, CancellationToken cancellationToken)
    {
        List<string> arguments = ["diff", "--cached", "--raw", "-z", "--no-renames", "--no-abbrev", "--diff-filter=AMT"];
        if (revision is not null)
        {
            arguments.Add(revision);
        }

        var result = await runner.RunAsync(
            repoPath,
            arguments,
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput;
    }

    private async Task<bool> HasMergeHeadAsync(string repoPath, CancellationToken cancellationToken)
    {
        var result = await runner.RunAsync(
            repoPath,
            ["rev-parse", "-q", "--verify", "MERGE_HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }
}
