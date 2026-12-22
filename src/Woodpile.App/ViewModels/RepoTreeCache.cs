using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>
/// Keeps the sorted children of folders for a repository. A tree oid never changes, so an entry
/// stays valid for every commit and branch. The oldest entries leave first.
/// </summary>
public sealed class RepoTreeCache
{
    public const int DefaultCapacity = 2000;

    private readonly object _gate = new();
    private readonly int _capacity;
    private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, IReadOnlyList<TreeEntry>>>> _nodes =
        new(StringComparer.Ordinal);
    private readonly LinkedList<KeyValuePair<string, IReadOnlyList<TreeEntry>>> _order = new();

    public RepoTreeCache(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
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

    public void Clear()
    {
        lock (_gate)
        {
            _nodes.Clear();
            _order.Clear();
        }
    }
}
