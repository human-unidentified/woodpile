using Woodpile.Core.Git;
using Woodpile.Core.Model;
using Woodpile.Core.Parsing;

namespace Woodpile.Core.Ops;

public sealed class WorktreeOps
{
    private readonly GitRunner _runner;
    private readonly WorktreeParser _worktreeParser;
    private readonly StatusParser _statusParser;

    public WorktreeOps(GitRunner runner)
    {
        _runner = runner;
        _worktreeParser = new WorktreeParser(runner);
        _statusParser = new StatusParser(runner);
    }

    public Task<IReadOnlyList<WorktreeInfo>> ListAsync(
        string repoPath,
        CancellationToken cancellationToken = default) =>
        _worktreeParser.ReadAsync(repoPath, cancellationToken);

    public Task<RepoStatus> ReadStatusAsync(
        string worktreePath,
        CancellationToken cancellationToken = default) =>
        _statusParser.ReadStatusAsync(worktreePath, cancellationToken);
}
