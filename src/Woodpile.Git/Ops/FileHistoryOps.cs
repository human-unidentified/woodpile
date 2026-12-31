using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class FileHistoryOps
{
    private readonly LogParser _logParser;
    private readonly DiffParser _diffParser;

    public FileHistoryOps(GitRunner runner)
    {
        _logParser = new LogParser(runner);
        _diffParser = new DiffParser(runner);
    }

    public IAsyncEnumerable<FileHistoryCommit> ReadHistoryAsync(
        string repoPath,
        string path,
        CancellationToken cancellationToken = default) =>
        _logParser.ReadFileHistoryAsync(repoPath, path, cancellationToken);

    public IAsyncEnumerable<FileHistoryCommit> ReadHistoryAsync(
        string repoPath,
        PathHistoryQuery query,
        CancellationToken cancellationToken = default) =>
        _logParser.ReadPathHistoryAsync(repoPath, query, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadCommitDiffAsync(
        string repoPath,
        string sha,
        string path,
        string? oldPath = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadCommitDiffAsync(repoPath, sha, path, oldPath, whitespace, maxFileBytes, cancellationToken);

    public Task<BoundedDiffResult> ReadCommitDiffBoundedAsync(
        string repoPath,
        string sha,
        PatchReadBudget budget,
        string? path = null,
        string? oldPath = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadCommitDiffBoundedAsync(repoPath, sha, budget, path, oldPath, whitespace, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadComparisonDiffAsync(
        string repoPath,
        string fromSha,
        string toSha,
        string path,
        string? oldPath = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadComparisonDiffAsync(repoPath, fromSha, toSha, path, oldPath, whitespace, cancellationToken: cancellationToken);

    public Task<BoundedDiffResult> ReadComparisonDiffBoundedAsync(
        string repoPath,
        string fromSha,
        string toSha,
        PatchReadBudget budget,
        string? path = null,
        string? oldPath = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadComparisonDiffBoundedAsync(
            repoPath,
            fromSha,
            toSha,
            budget,
            path,
            oldPath,
            whitespace,
            cancellationToken: cancellationToken);
}
