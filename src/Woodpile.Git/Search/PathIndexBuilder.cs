using System.Diagnostics;
using System.Globalization;
using System.Text;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.Git.Search;

public sealed class PathIndexBuilder
{
    // Each snapshot is a new ref, and the index would take its unsaved files as history.
    private const string WithoutSnapshots = "--exclude=" + SnapshotOps.SnapshotPrefix + "*";

    private readonly GitRunner _runner;
    private readonly ProcessPriorityClass _priorityClass;

    public PathIndexBuilder(GitRunner runner, ProcessPriorityClass priorityClass = ProcessPriorityClass.BelowNormal)
    {
        _runner = runner;
        _priorityClass = priorityClass;
    }

    public async Task BuildAsync(
        string repoPath,
        PathIndex index,
        string? cachePath,
        Action<int, int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var currentTips = await ReadRefTipsAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (index.IsComplete && TipsEqual(index.GetRefTips(), currentTips))
        {
            progress?.Invoke(index.CommitCount, index.CommitCount);
            return;
        }

        var oldTips = index.GetRefTips();
        var canIncremental = index.IsComplete && oldTips.Count > 0;
        if (canIncremental)
        {
            var oldSet = new HashSet<string>(oldTips, StringComparer.Ordinal);
            var addedTips = new List<string>();
            foreach (var tip in currentTips)
            {
                if (!oldSet.Contains(tip))
                {
                    addedTips.Add(tip);
                }
            }

            if (addedTips.Count == 0)
            {
                SaveComplete(index, currentTips, cachePath);
                progress?.Invoke(index.CommitCount, index.CommitCount);
                return;
            }

            try
            {
                await RunLogAsync(repoPath, index, addedTips, oldTips, true, cachePath, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (GitException)
            {
                await RunLogAsync(repoPath, index, [], [], false, cachePath, progress, cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            await RunLogAsync(repoPath, index, [], [], false, cachePath, progress, cancellationToken).ConfigureAwait(false);
        }

        SaveComplete(index, currentTips, cachePath);
    }

    private async Task RunLogAsync(
        string repoPath,
        PathIndex index,
        IReadOnlyList<string> addedTips,
        IReadOnlyList<string> oldTips,
        bool incremental,
        string? cachePath,
        Action<int, int>? progress,
        CancellationToken cancellationToken)
    {
        var revisionInput = incremental ? BuildRevisionInput(addedTips, oldTips) : null;
        var total = incremental
            ? await CountRangeAsync(repoPath, revisionInput!, cancellationToken).ConfigureAwait(false)
            : await CountCommitsAsync(repoPath, cancellationToken).ConfigureAwait(false);
        var processed = 0;
        var lastPercent = -1;
        string? currentSha = null;
        var currentPaths = new List<string>();
        var currentKnown = false;

        void ReportProgress()
        {
            var percent = total > 0 ? Math.Min(100, (int)(processed * 100L / total)) : 100;
            if (percent != lastPercent)
            {
                lastPercent = percent;
                progress?.Invoke(processed, total);
            }
        }

        void Flush()
        {
            if (currentSha is null)
            {
                return;
            }

            if (!currentKnown)
            {
                index.AddCommit(currentSha, currentPaths);
            }

            processed++;
            ReportProgress();
            currentSha = null;
            currentPaths = [];
            currentKnown = false;
        }

        try
        {
            var arguments = new List<string>
            {
                "log",
                "--no-show-signature",
                "--encoding=UTF-8",
            };
            if (!incremental)
            {
                arguments.Add(WithoutSnapshots);
                arguments.Add("--all");
            }

            arguments.Add("-z");
            arguments.Add("--format=%x01%H");
            arguments.Add("--name-only");
            // Rename detection reads file contents, and a partial clone downloads them.
            arguments.Add("--no-renames");
            if (incremental)
            {
                arguments.Add("--stdin");
            }

            var options = new GitOptions
            {
                BackgroundRead = true,
                PriorityClass = _priorityClass,
                StandardInput = revisionInput,
            };
            await foreach (var rawToken in _runner.StreamAsync(repoPath, arguments, '\0', options, cancellationToken).ConfigureAwait(false))
            {
                var token = rawToken.TrimStart('\n', '\r');
                if (token.Length == 0)
                {
                    continue;
                }

                if (token[0] == '\x01')
                {
                    Flush();
                    currentSha = token[1..].Trim();
                    currentKnown = index.ContainsCommit(currentSha);
                }
                else if (currentSha is not null && !currentKnown)
                {
                    currentPaths.Add(token);
                }
            }

            Flush();
        }
        catch (OperationCanceledException)
        {
            if (!string.IsNullOrEmpty(cachePath))
            {
                TrySave(cachePath, index);
            }

            throw;
        }
    }

    public async Task<int> CountCommitsAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-list", WithoutSnapshots, "--all", "--count"],
            new GitOptions
            {
                BackgroundRead = true,
                PriorityClass = _priorityClass,
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return ParseCount(result.StandardOutput);
    }

    private async Task<int> CountRangeAsync(string repoPath, string revisionInput, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-list", "--count", "--stdin"],
            new GitOptions
            {
                BackgroundRead = true,
                PriorityClass = _priorityClass,
                StandardInput = revisionInput,
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return ParseCount(result.StandardOutput);
    }

    private async Task<List<string>> ReadRefTipsAsync(string repoPath, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-list", WithoutSnapshots, "--all", "--no-walk"],
            new GitOptions
            {
                BackgroundRead = true,
                PriorityClass = _priorityClass,
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var tips = new List<string>();
        foreach (var line in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var sha = line.Trim();
            if (sha.Length == 40)
            {
                tips.Add(sha.ToLowerInvariant());
            }
        }

        tips.Sort(StringComparer.Ordinal);
        return tips;
    }

    private static string BuildRevisionInput(IReadOnlyList<string> newTips, IReadOnlyList<string> oldTips)
    {
        var builder = new StringBuilder();
        foreach (var tip in newTips)
        {
            builder.Append(tip).Append('\n');
        }

        foreach (var tip in oldTips)
        {
            builder.Append('^').Append(tip).Append('\n');
        }

        return builder.ToString();
    }

    private static int ParseCount(string output) =>
        int.TryParse(output.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
            ? count
            : -1;

    private static bool TipsEqual(IReadOnlyList<string> first, IReadOnlyList<string> second)
    {
        if (first.Count != second.Count)
        {
            return false;
        }

        for (var i = 0; i < first.Count; i++)
        {
            if (!string.Equals(first[i], second[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static void SaveComplete(PathIndex index, IReadOnlyList<string> tips, string? cachePath)
    {
        index.SetRefTips(tips);
        index.SetComplete(true);
        if (!string.IsNullOrEmpty(cachePath))
        {
            PathIndexCache.Save(cachePath, index);
        }
    }

    private static void TrySave(string cachePath, PathIndex index)
    {
        try
        {
            PathIndexCache.Save(cachePath, index);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
