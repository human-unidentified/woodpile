using System.ComponentModel;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

// Collects the working tree events of a watcher and drops those for paths that git ignores. Git answers for each path,
// so no ignore rule is read here. An answer is reused for a few seconds. An event that it hides waits, and then git
// answers again for it, so an old answer can delay a change but cannot lose it. Without a runner, all events count.
internal sealed class WorkingTreeChanges : IDisposable
{
    // Git needs about 0.1 s for this many paths. A larger burst counts as a change without a check.
    private const int MaxPending = 20_000;

    public static readonly TimeSpan DefaultCheckLimit = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ReuseTime = TimeSpan.FromSeconds(5);

    private readonly string _root;
    private readonly GitRunner? _runner;
    private readonly Action _schedule;
    private readonly TimeSpan _checkLimit;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly ITimer _reuseTimer;
    // A path with "/" at the end is a folder.
    private HashSet<string> _pending = new(StringComparer.Ordinal);
    private HashSet<string> _hidden = new(StringComparer.Ordinal);
    private IgnoredPathFilter _ignored = new();
    private bool _disposed;

    /// <param name="schedule">Asks the watcher to call <see cref="TakeVisibleAsync"/> soon.</param>
    public WorkingTreeChanges(
        string root,
        GitRunner? runner,
        Action schedule,
        TimeSpan checkLimit,
        TimeProvider? time = null)
    {
        _checkLimit = checkLimit;
        _root = root;
        _runner = runner;
        _schedule = schedule;
        _reuseTimer = (time ?? TimeProvider.System).CreateTimer(
            _ => OnReuseEnd(),
            null,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);
    }

    /// <summary>False when the event needs no check now.</summary>
    public bool Add(string fullPath, WatcherChangeTypes change)
    {
        var path = Path.GetRelativePath(_root, fullPath).Replace(Path.DirectorySeparatorChar, '/');
        lock (_gate)
        {
            var covering = _ignored.FindCovering(path);
            if (covering is not null && (covering != path || change == WatcherChangeTypes.Changed))
            {
                _hidden.Add(covering == path ? path : covering + "/");
                return false;
            }

            // The rules changed, or a known path can be another thing now, for example a file in place of a folder.
            if (IsIgnoreFile(path) || (change != WatcherChangeTypes.Changed && _ignored.HasPathAtOrUnder(path)))
            {
                ForgetIgnored();
            }
        }

        // A folder gets "Changed" when an entry in it changes. The entry has its own event.
        if (change == WatcherChangeTypes.Changed && Directory.Exists(fullPath))
        {
            return false;
        }

        lock (_gate)
        {
            if (_pending.Count < MaxPending)
            {
                _pending.Add(path);
            }
        }

        return true;
    }

    /// <summary>Drops the collected paths and all answers of git. For a caller that reports a change anyway.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            ForgetIgnored();
            _pending.Clear();
        }
    }

    /// <summary>Takes the collected paths. True when git can show a change for one of them.</summary>
    public async Task<bool> TakeVisibleAsync()
    {
        HashSet<string> paths;
        IgnoredPathFilter known;
        CancellationTokenSource limit;
        lock (_gate)
        {
            if (_disposed || _pending.Count == 0)
            {
                return false;
            }

            if (_runner is null || _pending.Count >= MaxPending)
            {
                _pending.Clear();
                return true;
            }

            paths = _pending;
            _pending = new HashSet<string>(StringComparer.Ordinal);
            known = _ignored;
            limit = CancellationTokenSource.CreateLinkedTokenSource(_cancellation.Token);
        }

        using (limit)
        {
            limit.CancelAfter(_checkLimit);
            try
            {
                return await AnyVisibleAsync(_runner, string.Empty, paths, known, limit.Token).ConfigureAwait(false);
            }
            // A failed or slow check means no filter, so the events count.
            catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException
                or ArgumentException or Win32Exception or InvalidOperationException or OperationCanceledException)
            {
                return true;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _reuseTimer.Dispose();
            _cancellation.Cancel();
            _cancellation.Dispose();
        }
    }

    // "prefix" is the folder of the repository that owns the paths: empty for the watched tree, "libs/child/" for a
    // submodule. Each repository has its own rules and its own index.
    private async Task<bool> AnyVisibleAsync(
        GitRunner runner,
        string prefix,
        IReadOnlyCollection<string> paths,
        IgnoredPathFilter known,
        CancellationToken cancellationToken)
    {
        var repositoryPath = Path.Combine(_root, prefix);
        var repositories = new Dictionary<string, bool>(StringComparer.Ordinal);
        var ignored = await ReadIgnoredAsync(runner, repositoryPath, paths, cancellationToken).ConfigureAwait(false);

        // The ignored part of the path or the nested repository that decides about it. Null when the path is visible.
        string? FindOwner(string path)
        {
            // A "!" rule can show a file in a folder that "name/*" matches, so the answer for the path itself counts too.
            var isIgnored = path.EndsWith('/') || ignored.Contains(path);
            return IgnoredPathFilter.PartsOf(path).FirstOrDefault(part =>
                // An ignored ".gitignore" still changes the status, unless its whole folder is ignored.
                (isIgnored && ignored.Contains(part) && !(part == path && IsIgnoreFile(path))) || (part != path && IsRepository(part)));
        }

        bool IsRepository(string folder)
        {
            if (!repositories.TryGetValue(folder, out var exists))
            {
                repositories[folder] = exists = Path.Exists(Path.Combine(repositoryPath, folder, ".git"));
            }

            return exists;
        }

        // Most real edits end here, after one short git command.
        if (paths.Any(path => FindOwner(path) is null))
        {
            return true;
        }

        if (ignored.Count > 0)
        {
            await RemoveTrackedAsync(runner, repositoryPath, ignored, cancellationToken).ConfigureAwait(false);
        }

        var hiding = new HashSet<string>(StringComparer.Ordinal);
        var nested = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            var owner = FindOwner(path);
            if (owner is null)
            {
                return true;
            }

            if (ignored.Contains(owner))
            {
                hiding.Add(owner);
                continue;
            }

            if (!nested.TryGetValue(owner, out var inner))
            {
                nested[owner] = inner = [];
            }

            inner.Add(path[(owner.Length + 1)..]);
        }

        // Nobody watches the index of a nested repository, so its answers are not reused.
        if (prefix.Length == 0)
        {
            Remember(known, hiding);
        }

        foreach (var (root, inner) in nested)
        {
            if (inner.Any(path => path is "" or ".git" || path.StartsWith(".git/", StringComparison.Ordinal))
                || await AnyVisibleAsync(runner, prefix + root + "/", inner, known, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    // Asks about each path and each folder above it. A tracked path can be in the answer too.
    private static async Task<HashSet<string>> ReadIgnoredAsync(
        GitRunner runner,
        string repositoryPath,
        IReadOnlyCollection<string> paths,
        CancellationToken cancellationToken)
    {
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            folders.UnionWith(IgnoredPathFilter.PartsOf(path).Where(part => part != path));
        }

        // A deleted folder matches a "name/" rule only with the slash. An existing folder must not have it: with the
        // slash, "name/*" matches too, although a "!" rule can still show a file in that folder.
        var queries = folders
            .Select(folder => Path.Exists(Path.Combine(repositoryPath, folder)) ? folder : folder + "/")
            .Concat(paths.Where(path => !path.EndsWith('/') && !folders.Contains(path)));
        var answer = await IgnoredCollisionReader.ReadIgnoredAsync(runner, repositoryPath, queries, cancellationToken).ConfigureAwait(false);
        return answer.Select(path => path.TrimEnd('/')).ToHashSet(StringComparer.Ordinal);
    }

    // The index can have another case than the disk. Then git still shows the change on a disk that ignores case.
    private static async Task RemoveTrackedAsync(
        GitRunner runner,
        string repositoryPath,
        HashSet<string> ignored,
        CancellationToken cancellationToken)
    {
        var untracked = new HashSet<string>(ignored, StringComparer.OrdinalIgnoreCase);
        var lookup = untracked.GetAlternateLookup<ReadOnlySpan<char>>();
        var options = new GitOptions { BackgroundRead = true };
        await foreach (var path in runner.StreamAsync(repositoryPath, ["ls-files", "-z"], '\0', options, cancellationToken).ConfigureAwait(false))
        {
            for (var separator = path.IndexOf('/'); separator >= 0; separator = path.IndexOf('/', separator + 1))
            {
                lookup.Remove(path.AsSpan(0, separator));
            }

            untracked.Remove(path);
        }

        ignored.RemoveWhere(path => !untracked.Contains(path));
    }

    private void Remember(IgnoredPathFilter known, HashSet<string> hiding)
    {
        lock (_gate)
        {
            // Another list means that the rules changed during the check.
            if (_disposed || known != _ignored || hiding.Count == 0)
            {
                return;
            }

            if (_ignored.IsEmpty)
            {
                _reuseTimer.Change(ReuseTime, Timeout.InfiniteTimeSpan);
            }

            foreach (var path in hiding)
            {
                _ignored.Add(path);
            }
        }
    }

    private void OnReuseEnd()
    {
        bool check;
        lock (_gate)
        {
            check = _hidden.Count > 0;
            ForgetIgnored();
        }

        if (check)
        {
            _schedule();
        }
    }

    // Called under the lock. The hidden events need a new answer.
    private void ForgetIgnored()
    {
        _ignored = new IgnoredPathFilter();
        _pending.UnionWith(_hidden);
        _hidden = new HashSet<string>(StringComparer.Ordinal);
    }

    private static bool IsIgnoreFile(string path) =>
        Path.GetFileName(path.AsSpan()).Equals(".gitignore", StringComparison.OrdinalIgnoreCase);
}
