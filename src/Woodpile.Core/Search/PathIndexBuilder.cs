using System.Diagnostics;
using System.Globalization;
using Woodpile.Core.Git;

namespace Woodpile.Core.Search;

public sealed class PathIndexBuilder
{
    private readonly GitRunner _runner;

    public PathIndexBuilder(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task BuildAsync(
        string repoPath,
        PathIndex index,
        string? cachePath,
        Action<int, int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var total = await CountCommitsAsync(repoPath, cancellationToken).ConfigureAwait(false);
        if (index.IsComplete && total >= 0 && total == index.CommitCount)
        {
            progress?.Invoke(total, total);
            return;
        }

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
                "--all",
                "-z",
                "--format=%x01%H",
                "--name-only",
            };
            var options = new GitOptions
            {
                BackgroundRead = true,
                PriorityClass = ProcessPriorityClass.BelowNormal,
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

        index.SetComplete(true);
        if (!string.IsNullOrEmpty(cachePath))
        {
            PathIndexCache.Save(cachePath, index);
        }
    }

    public async Task<int> CountCommitsAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["rev-list", "--all", "--count"],
            new GitOptions
            {
                BackgroundRead = true,
                PriorityClass = ProcessPriorityClass.BelowNormal,
            },
            cancellationToken).ConfigureAwait(false);
        return int.TryParse(result.StandardOutput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
            ? count
            : -1;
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
