using Woodpile.Core.Git;
using Woodpile.Core.Model;
using Woodpile.Core.Parsing;

namespace Woodpile.Core.Ops;

public sealed class FileHistoryOps
{
    private readonly GitRunner _runner;
    private readonly LogParser _logParser;
    private readonly DiffParser _diffParser;

    public FileHistoryOps(GitRunner runner)
    {
        _runner = runner;
        _logParser = new LogParser(runner);
        _diffParser = new DiffParser(runner);
    }

    public IAsyncEnumerable<Commit> ReadHistoryAsync(
        string repoPath,
        string path,
        CancellationToken cancellationToken = default) =>
        _logParser.ReadFileHistoryAsync(repoPath, path, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadCommitDiffAsync(
        string repoPath,
        string sha,
        string path,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadCommitDiffAsync(repoPath, sha, path, cancellationToken);

    public async Task<IReadOnlyList<DiffFile>> ReadComparisonDiffAsync(
        string repoPath,
        string fromSha,
        string toSha,
        string path,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["diff", "--no-color", "--no-ext-diff", "-M", fromSha, toSha, "--", path],
            new GitOptions { BackgroundRead = true },
            cancellationToken).ConfigureAwait(false);
        return DiffParser.Parse(result.StandardOutput);
    }
}
