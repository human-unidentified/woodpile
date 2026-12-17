using Woodpile.Core.Git;
using Woodpile.Core.Model;
using Woodpile.Core.Parsing;

namespace Woodpile.Core.Ops;

public sealed class RepoSession
{
    private readonly LogParser _logParser;
    private readonly RefParser _refParser;
    private readonly StatusParser _statusParser;
    private readonly DiffParser _diffParser;
    private readonly WorktreeParser _worktreeParser;
    private readonly SubmoduleParser _submoduleParser;

    private RepoSession(
        string repoPath,
        string gitDir,
        string commonDir,
        GitRunner runner)
    {
        RepoPath = repoPath;
        GitDir = gitDir;
        CommonDir = commonDir;
        Runner = runner;
        _logParser = new LogParser(runner);
        _refParser = new RefParser(runner);
        _statusParser = new StatusParser(runner);
        _diffParser = new DiffParser(runner);
        _worktreeParser = new WorktreeParser(runner);
        _submoduleParser = new SubmoduleParser(runner);
    }

    public event EventHandler<RepoChangeKind>? Changed;

    public string RepoPath { get; }

    public string GitDir { get; }

    public string CommonDir { get; }

    public GitRunner Runner { get; }

    public static async Task<RepoSession> OpenAsync(
        GitRunner runner,
        string path,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Repository path is required.", nameof(path));
        }

        var fullPath = System.IO.Path.GetFullPath(path);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"Repository path does not exist: '{fullPath}'.");
        }

        var result = await runner.RunAsync(
            fullPath,
            ["rev-parse", "--git-dir", "--git-common-dir", "--show-toplevel"],
            new GitOptions { BackgroundRead = true },
            cancellationToken).ConfigureAwait(false);

        var lines = result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .ToArray();

        if (lines.Length < 3)
        {
            throw new InvalidOperationException("Git did not return repository paths.");
        }

        var gitDir = ResolvePath(fullPath, lines[0]);
        var commonDir = ResolvePath(fullPath, lines[1]);
        var repoPath = ResolvePath(fullPath, lines[2]);

        return new RepoSession(repoPath, gitDir, commonDir, runner);
    }

    public void NotifyChanged(RepoChangeKind kind) => Changed?.Invoke(this, kind);

    public IAsyncEnumerable<Commit> ReadHistoryAsync(HistoryScope scope, CancellationToken cancellationToken = default) =>
        _logParser.ReadHistoryAsync(RepoPath, scope, cancellationToken);

    public Task<string> ReadBodyAsync(string sha, CancellationToken cancellationToken = default) =>
        _logParser.ReadBodyAsync(RepoPath, sha, cancellationToken);

    public Task<IReadOnlyList<RefInfo>> ReadRefsAsync(CancellationToken cancellationToken = default) =>
        _refParser.ReadRefsAsync(RepoPath, cancellationToken);

    public Task<HeadInfo> ReadHeadAsync(CancellationToken cancellationToken = default) =>
        _refParser.ReadHeadAsync(RepoPath, cancellationToken);

    public Task<RepoStatus> ReadStatusAsync(CancellationToken cancellationToken = default) =>
        _statusParser.ReadStatusAsync(RepoPath, cancellationToken);

    public Task<IReadOnlyList<string>> ReadUntrackedFilesAsync(string folderPath, CancellationToken cancellationToken = default) =>
        _statusParser.ReadUntrackedFilesAsync(RepoPath, folderPath, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadCommitDiffAsync(string sha, string? path = null, CancellationToken cancellationToken = default) =>
        _diffParser.ReadCommitDiffAsync(RepoPath, sha, path, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadWorkingDiffAsync(string? path = null, bool staged = false, CancellationToken cancellationToken = default) =>
        _diffParser.ReadWorkingDiffAsync(RepoPath, path, staged, cancellationToken);

    public Task<IReadOnlyList<FileChange>> ReadCommitFileChangesAsync(string sha, CancellationToken cancellationToken = default) =>
        _diffParser.ReadCommitFileChangesAsync(RepoPath, sha, cancellationToken);

    public Task<IReadOnlyList<WorktreeInfo>> ReadWorktreesAsync(CancellationToken cancellationToken = default) =>
        _worktreeParser.ReadAsync(RepoPath, cancellationToken);

    public Task<IReadOnlyList<SubmoduleInfo>> ReadSubmodulesAsync(CancellationToken cancellationToken = default) =>
        _submoduleParser.ReadAsync(RepoPath, cancellationToken);

    private static string ResolvePath(string baseDirectory, string value)
    {
        var trimmed = value.Trim();
        return System.IO.Path.IsPathRooted(trimmed)
            ? System.IO.Path.GetFullPath(trimmed)
            : System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDirectory, trimmed));
    }
}
