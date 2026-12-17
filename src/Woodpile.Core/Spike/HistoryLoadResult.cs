namespace Woodpile.Core.Spike;

public sealed record HistoryLoadResult(
    int CommitCount,
    long FirstBatchMs,
    long LogMs,
    long StatusMs,
    int StatusExitCode);
