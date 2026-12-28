using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>
/// Keeps the sorted children of folders and the full path lists of commits for a repository.
/// A tree oid never changes, so an entry stays valid for every commit and branch.
/// The oldest entries leave first. The path lists are large, so only a few of them are kept.
/// </summary>
public sealed class RepoTreeCache
{
    public const int DefaultCapacity = 2000;
    public const int DefaultPathListCapacity = 2;

    private readonly object _gate = new();
    private readonly int _capacity;
    private readonly int _pathListCapacity;
    private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, IReadOnlyList<TreeEntry>>>> _nodes =
        new(StringComparer.Ordinal);
    private readonly LinkedList<KeyValuePair<string, IReadOnlyList<TreeEntry>>> _order = new();
    private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, IReadOnlyList<string>>>> _pathNodes =
        new(StringComparer.Ordinal);
    private readonly LinkedList<KeyValuePair<string, IReadOnlyList<string>>> _pathOrder = new();
    private readonly Dictionary<string, PathListLoad> _pathLoads = new(StringComparer.Ordinal);

    public RepoTreeCache(int capacity = DefaultCapacity, int pathListCapacity = DefaultPathListCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pathListCapacity, 1);
        _capacity = capacity;
        _pathListCapacity = pathListCapacity;
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _nodes.Count;
            }
        }
    }

    public int PathListCount
    {
        get
        {
            lock (_gate)
            {
                return _pathNodes.Count;
            }
        }
    }

    public bool TryGet(string key, out IReadOnlyList<TreeEntry> entries)
    {
        lock (_gate)
        {
            if (_nodes.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                entries = node.Value.Value;
                return true;
            }
        }

        entries = [];
        return false;
    }

    public void Set(string key, IReadOnlyList<TreeEntry> entries)
    {
        lock (_gate)
        {
            if (_nodes.TryGetValue(key, out var existing))
            {
                _order.Remove(existing);
            }

            var node = new LinkedListNode<KeyValuePair<string, IReadOnlyList<TreeEntry>>>(new(key, entries));
            _order.AddFirst(node);
            _nodes[key] = node;
            while (_nodes.Count > _capacity)
            {
                var oldest = _order.Last!;
                _order.RemoveLast();
                _nodes.Remove(oldest.Value.Key);
            }
        }
    }

    public bool TryGetPathList(string treeOid, out IReadOnlyList<string> paths)
    {
        lock (_gate)
        {
            return TryGetPathListLocked(treeOid, out paths);
        }
    }

    public void SetPathList(string treeOid, IReadOnlyList<string> paths)
    {
        lock (_gate)
        {
            AddPathListLocked(treeOid, paths);
        }
    }

    /// <summary>
    /// Returns the completed path list for a tree oid, or starts one shared load for all callers.
    /// The result is cached only after the stream ends without an error. When the last waiting caller
    /// cancels, the shared load is cancelled too.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetPathListAsync(
        string treeOid,
        Func<CancellationToken, Task<IReadOnlyList<string>>> load,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(treeOid);
        ArgumentNullException.ThrowIfNull(load);
        cancellationToken.ThrowIfCancellationRequested();
        PathListLoad entry;
        var created = false;
        lock (_gate)
        {
            if (TryGetPathListLocked(treeOid, out var cached))
            {
                return cached;
            }

            if (!_pathLoads.TryGetValue(treeOid, out entry!))
            {
                entry = new PathListLoad();
                _pathLoads.Add(treeOid, entry);
                created = true;
            }

            entry.Waiters++;
        }

        if (created)
        {
            _ = RunPathListLoadAsync(treeOid, entry, load);
        }

        var abandoned = 0;
        void Abandon()
        {
            if (Interlocked.Exchange(ref abandoned, 1) == 0)
            {
                AbandonPathListLoad(treeOid, entry);
            }
        }

        using var registration = cancellationToken.Register(Abandon);
        try
        {
            return await entry.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Abandon();
            throw;
        }
    }

    public void Clear()
    {
        List<PathListLoad>? pending = null;
        lock (_gate)
        {
            _nodes.Clear();
            _order.Clear();
            _pathNodes.Clear();
            _pathOrder.Clear();
            if (_pathLoads.Count > 0)
            {
                pending = [];
                foreach (var entry in _pathLoads.Values)
                {
                    entry.Finished = true;
                    entry.Cancelled = true;
                    pending.Add(entry);
                }

                _pathLoads.Clear();
            }
        }

        if (pending is not null)
        {
            foreach (var entry in pending)
            {
                CancelSource(entry.Source);
            }
        }
    }

    private bool TryGetPathListLocked(string treeOid, out IReadOnlyList<string> paths)
    {
        if (_pathNodes.TryGetValue(treeOid, out var node))
        {
            _pathOrder.Remove(node);
            _pathOrder.AddFirst(node);
            paths = node.Value.Value;
            return true;
        }

        paths = [];
        return false;
    }

    private void AddPathListLocked(string treeOid, IReadOnlyList<string> paths)
    {
        if (_pathNodes.TryGetValue(treeOid, out var existing))
        {
            _pathOrder.Remove(existing);
        }

        var node = new LinkedListNode<KeyValuePair<string, IReadOnlyList<string>>>(new(treeOid, paths));
        _pathOrder.AddFirst(node);
        _pathNodes[treeOid] = node;
        while (_pathNodes.Count > _pathListCapacity)
        {
            var oldest = _pathOrder.Last!;
            _pathOrder.RemoveLast();
            _pathNodes.Remove(oldest.Value.Key);
        }
    }

    private PathListLoad? CurrentLoad(string treeOid) =>
        _pathLoads.TryGetValue(treeOid, out var entry) ? entry : null;

    private async Task RunPathListLoadAsync(
        string treeOid,
        PathListLoad entry,
        Func<CancellationToken, Task<IReadOnlyList<string>>> load)
    {
        try
        {
            var paths = await load(entry.Source.Token).ConfigureAwait(false);
            entry.Source.Token.ThrowIfCancellationRequested();
            bool cache;
            lock (_gate)
            {
                cache = !entry.Cancelled && ReferenceEquals(CurrentLoad(treeOid), entry);
                entry.Finished = true;
                if (cache)
                {
                    _pathLoads.Remove(treeOid);
                    AddPathListLocked(treeOid, paths);
                }
                else if (ReferenceEquals(CurrentLoad(treeOid), entry))
                {
                    _pathLoads.Remove(treeOid);
                }
            }

            if (cache)
            {
                entry.Completion.TrySetResult(paths);
            }
            else
            {
                entry.Completion.TrySetCanceled();
            }
        }
        catch (OperationCanceledException)
        {
            FinishFailedLoad(treeOid, entry);
            entry.Completion.TrySetCanceled();
        }
        catch (Exception exception)
        {
            FinishFailedLoad(treeOid, entry);
            if (entry.Cancelled)
            {
                entry.Completion.TrySetCanceled();
            }
            else
            {
                entry.Completion.TrySetException(exception);
            }
        }
        finally
        {
            entry.Source.Dispose();
        }
    }

    private void FinishFailedLoad(string treeOid, PathListLoad entry)
    {
        lock (_gate)
        {
            if (!entry.Finished && ReferenceEquals(CurrentLoad(treeOid), entry))
            {
                _pathLoads.Remove(treeOid);
            }

            entry.Finished = true;
        }
    }

    private void AbandonPathListLoad(string treeOid, PathListLoad entry)
    {
        var cancel = false;
        lock (_gate)
        {
            if (entry.Finished || !ReferenceEquals(CurrentLoad(treeOid), entry))
            {
                return;
            }

            entry.Waiters--;
            if (entry.Waiters <= 0)
            {
                entry.Finished = true;
                entry.Cancelled = true;
                _pathLoads.Remove(treeOid);
                cancel = true;
            }
        }

        if (cancel)
        {
            CancelSource(entry.Source);
        }
    }

    private static void CancelSource(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private sealed class PathListLoad
    {
        public CancellationTokenSource Source { get; } = new();

        public TaskCompletionSource<IReadOnlyList<string>> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Waiters { get; set; }

        public bool Finished { get; set; }

        public bool Cancelled { get; set; }
    }
}
