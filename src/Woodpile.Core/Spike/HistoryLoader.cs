using System.Diagnostics;
using System.Text;

namespace Woodpile.Core.Spike;

public sealed class HistoryLoader
{
    public const int FirstBatchSize = 200;

    public async Task<HistoryLoadResult> LoadAsync(
        string repoPath,
        CompactCommitStore store,
        Action<long>? firstBatchLoaded,
        CancellationToken cancellationToken = default)
    {
        var logWatch = Stopwatch.StartNew();
        long firstBatchMs = -1;

        var logArguments = new List<string> { "log", "--all" };
        // Without a commit-graph, --date-order makes git walk the whole history before emitting the first row.
        if (HasCommitGraph(repoPath))
        {
            logArguments.Add("--date-order");
        }

        logArguments.Add("-z");
        logArguments.Add("--format=%H%x1f%P%x1f%an%x1f%at%x1f%s");
        var psi = CreateStartInfo(repoPath, logArguments);

        using (var process = new Process { StartInfo = psi })
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start git.");
            }

            using var cancellationRegistration = cancellationToken.Register(() => TryKill(process));
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

            var buffer = new byte[64 * 1024];
            var record = new byte[4096];
            var recordLength = 0;
            var stream = process.StandardOutput.BaseStream;

            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
            {
                for (var i = 0; i < read; i++)
                {
                    var value = buffer[i];
                    if (value == 0)
                    {
                        if (recordLength > 0)
                        {
                            ParseAndAdd(record.AsSpan(0, recordLength), store);
                            recordLength = 0;

                            if (store.Count == FirstBatchSize && firstBatchMs < 0)
                            {
                                firstBatchMs = logWatch.ElapsedMilliseconds;
                                firstBatchLoaded?.Invoke(firstBatchMs);
                            }
                        }
                    }
                    else
                    {
                        if (recordLength == record.Length)
                        {
                            Array.Resize(ref record, record.Length * 2);
                        }

                        record[recordLength++] = value;
                    }
                }
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            var logMs = logWatch.ElapsedMilliseconds;

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"git log failed with exit code {process.ExitCode}: {stderr}");
            }

            var (statusMs, statusExitCode) = await MeasureStatusAsync(repoPath, cancellationToken).ConfigureAwait(false);
            return new HistoryLoadResult(store.Count, firstBatchMs, logMs, statusMs, statusExitCode);
        }
    }

    private static async Task<(long StatusMs, int ExitCode)> MeasureStatusAsync(string repoPath, CancellationToken cancellationToken)
    {
        var psi = CreateStartInfo(repoPath, ["status", "--porcelain=v2", "-z", "--branch"]);
        using var process = new Process { StartInfo = psi };
        var watch = Stopwatch.StartNew();

        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start git status.");
        }

        using var cancellationRegistration = cancellationToken.Register(() => TryKill(process));
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        _ = await stderrTask.ConfigureAwait(false);
        watch.Stop();

        return (watch.ElapsedMilliseconds, process.ExitCode);
    }

    private static void ParseAndAdd(ReadOnlySpan<byte> record, CompactCommitStore store)
    {
        Span<int> separators = stackalloc int[4];
        var searchStart = 0;

        for (var i = 0; i < separators.Length; i++)
        {
            var relative = record[searchStart..].IndexOf((byte)0x1F);
            if (relative < 0)
            {
                return;
            }

            separators[i] = searchStart + relative;
            searchStart = separators[i] + 1;
        }

        var sha = record[..separators[0]];
        var author = record[(separators[1] + 1)..separators[2]];
        var dateSpan = record[(separators[2] + 1)..separators[3]];
        var subject = record[(separators[3] + 1)..];

        var unixSeconds = 0;
        foreach (var value in dateSpan)
        {
            if (value is < (byte)'0' or > (byte)'9')
            {
                return;
            }

            unixSeconds = (unixSeconds * 10) + (value - '0');
        }

        store.Add(sha, author, unixSeconds, subject);
    }

    private static bool HasCommitGraph(string repoPath)
    {
        var gitDir = Path.Combine(repoPath, ".git");
        if (File.Exists(gitDir))
        {
            foreach (var line in File.ReadLines(gitDir))
            {
                if (line.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase))
                {
                    var target = line["gitdir:".Length..].Trim();
                    gitDir = Path.IsPathRooted(target) ? target : Path.GetFullPath(Path.Combine(repoPath, target));
                    break;
                }
            }
        }

        return File.Exists(Path.Combine(gitDir, "objects", "info", "commit-graph"))
            || File.Exists(Path.Combine(gitDir, "objects", "info", "commit-graphs", "commit-graph-chain"));
    }

    private static ProcessStartInfo CreateStartInfo(string repoPath, IReadOnlyList<string> arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = repoPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8,
        };

        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("core.quotepath=false");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("color.ui=false");

        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["LC_ALL"] = "C";
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        return psi;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
    }
}
