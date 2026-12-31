using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class RepoSession
{
    private readonly LogParser _logParser;
    private readonly RefParser _refParser;
    private readonly StatusParser _statusParser;
    private readonly DiffParser _diffParser;
    private readonly WorktreeParser _worktreeParser;
    private readonly SubmoduleParser _submoduleParser;
    private readonly SemaphoreSlim _mutatingGate;

    private RepoSession(
        string repoPath,
        string gitDir,
        string commonDir,
        GitRunner runner,
        SemaphoreSlim mutatingGate)
    {
        RepoPath = repoPath;
        GitDir = gitDir;
        CommonDir = commonDir;
        Runner = runner;
        _mutatingGate = mutatingGate;
        _logParser = new LogParser(runner);
        _refParser = new RefParser(runner);
        _statusParser = new StatusParser(runner);
        _diffParser = new DiffParser(runner);
        _worktreeParser = new WorktreeParser(runner);
        _submoduleParser = new SubmoduleParser(runner);
    }

    public string RepoPath { get; }

    public string GitDir { get; }

    public string CommonDir { get; }

    public GitRunner Runner { get; }

    public static async Task<RepoSession> OpenAsync(
        GitRunner runner,
        string path,
        Func<string, SemaphoreSlim>? mutatingGateFactory = null,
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
            cancellationToken: cancellationToken).ConfigureAwait(false);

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
        var mutatingGate = mutatingGateFactory?.Invoke(commonDir) ?? new SemaphoreSlim(1, 1);

        return new RepoSession(repoPath, gitDir, commonDir, runner, mutatingGate);
    }

    public async Task<T> RunMutatingAsync<T>(
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        await _mutatingGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await action(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _mutatingGate.Release();
        }
    }

    public async Task RunMutatingAsync(
        Func<CancellationToken, Task> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        await _mutatingGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await action(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _mutatingGate.Release();
        }
    }

    public async Task<bool> TryRunMutatingAsync(
        Func<CancellationToken, Task> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!await _mutatingGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        try
        {
            await action(cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _mutatingGate.Release();
        }
    }

    public IAsyncEnumerable<Commit> ReadHistoryAsync(HistoryScope scope, CancellationToken cancellationToken = default) =>
        _logParser.ReadHistoryAsync(RepoPath, scope, cancellationToken);

    public Task<bool> IsObjectMissingAsync(string oid, CancellationToken cancellationToken = default) =>
        _logParser.IsObjectMissingAsync(RepoPath, oid, cancellationToken);

    public Task<string> ReadBodyAsync(string sha, CancellationToken cancellationToken = default) =>
        _logParser.ReadBodyAsync(RepoPath, sha, cancellationToken);

    public Task<IReadOnlyList<RefInfo>> ReadRefsAsync(CancellationToken cancellationToken = default) =>
        _refParser.ReadRefsAsync(RepoPath, cancellationToken);

    public Task<RefSnapshot> ReadRefsSnapshotAsync(CancellationToken cancellationToken = default) =>
        _refParser.ReadRefsSnapshotAsync(RepoPath, cancellationToken);

    public Task<HeadInfo> ReadHeadAsync(CancellationToken cancellationToken = default) =>
        _refParser.ReadHeadAsync(RepoPath, cancellationToken);

    public Task<RepoStatus> ReadStatusAsync(bool ignoreDirtySubmodules = false, CancellationToken cancellationToken = default) =>
        _statusParser.ReadStatusAsync(RepoPath, ignoreDirtySubmodules, GitDir, cancellationToken);

    public Task<IReadOnlyList<string>> ReadUntrackedFilesAsync(string folderPath, CancellationToken cancellationToken = default) =>
        _statusParser.ReadUntrackedFilesAsync(RepoPath, folderPath, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadCommitDiffAsync(
        string sha,
        string? path = null,
        string? oldPath = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadCommitDiffAsync(RepoPath, sha, path, oldPath, whitespace, maxFileBytes, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadCommitDiffAsync(
        string sha,
        IReadOnlyList<string> paths,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadCommitDiffAsync(RepoPath, sha, paths, whitespace, maxFileBytes, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadWorkingDiffAsync(
        string? path = null,
        bool staged = false,
        string? oldPath = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadWorkingDiffAsync(RepoPath, path, staged, oldPath, whitespace, maxFileBytes, cancellationToken);

    /// <inheritdoc cref="DiffParser.ReadWorkingDiffOfManyAsync"/>
    public Task<IReadOnlyList<DiffFile>> ReadWorkingDiffOfManyAsync(
        IReadOnlyList<string> paths,
        bool staged,
        bool renames,
        DiffWhitespace whitespace,
        int? maxFileBytes,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadWorkingDiffOfManyAsync(RepoPath, paths, staged, renames, whitespace, maxFileBytes, cancellationToken);

    public Task<IReadOnlyList<FileChange>> ReadCommitFileChangesAsync(string sha, CancellationToken cancellationToken = default) =>
        _diffParser.ReadCommitFileChangesAsync(RepoPath, sha, cancellationToken);

    public Task<IReadOnlyList<FileChange>> ReadComparisonFileChangesAsync(
        string fromSha,
        string toSha,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadComparisonFileChangesAsync(RepoPath, fromSha, toSha, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadComparisonDiffAsync(
        string fromSha,
        string toSha,
        string? path = null,
        string? oldPath = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadComparisonDiffAsync(RepoPath, fromSha, toSha, path, oldPath, whitespace, maxFileBytes, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadComparisonDiffAsync(
        string fromSha,
        string toSha,
        IReadOnlyList<string> paths,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default) =>
        _diffParser.ReadComparisonDiffAsync(RepoPath, fromSha, toSha, paths, whitespace, maxFileBytes, cancellationToken);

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
