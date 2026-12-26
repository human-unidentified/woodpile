namespace Woodpile.App.ViewModels.Syntax;

/// <summary>
/// Colors of files by content id and language, also for a content that gets none. It drops the least
/// recently used file when the estimated memory is over the limit. It is safe on any thread.
/// </summary>
public sealed class SyntaxCache(long maxBytes = SyntaxCache.DefaultMaxBytes)
{
    public const long DefaultMaxBytes = 32 * 1024 * 1024;

    private const long EmptyEntryBytes = 200;

    private readonly object _gate = new();
    private readonly Dictionary<(string Id, string Language), LinkedListNode<Item>> _items = [];
    private readonly LinkedList<Item> _newestFirst = [];
    private long _bytes;

    public void Clear()
    {
        lock (_gate)
        {
            _items.Clear();
            _newestFirst.Clear();
            _bytes = 0;
        }
    }

    /// <returns>Null when the file is not in the cache, or only with fewer lines than asked for.</returns>
    public Entry? Find(string id, string language, int lines)
    {
        lock (_gate)
        {
            if (!_items.TryGetValue((id, language), out var node) || !node.Value.Entry.Answers(lines))
            {
                return null;
            }

            _newestFirst.Remove(node);
            _newestFirst.AddFirst(node);
            return node.Value.Entry;
        }
    }

    public void Add(string id, string language, Entry entry)
    {
        var size = entry.Colors?.EstimatedBytes ?? EmptyEntryBytes;
        lock (_gate)
        {
            if (_items.Remove((id, language), out var old))
            {
                _newestFirst.Remove(old);
                _bytes -= old.Value.Bytes;
            }

            if (size > maxBytes)
            {
                return;
            }

            _items.Add((id, language), _newestFirst.AddFirst(new Item(id, language, entry, size)));
            _bytes += size;
            while (_bytes > maxBytes && _newestFirst.Last is { } last)
            {
                _newestFirst.RemoveLast();
                _items.Remove((last.Value.Id, last.Value.Language));
                _bytes -= last.Value.Bytes;
            }
        }
    }

    /// <param name="Colors">Null when this content gets no colors, for example a binary file.</param>
    /// <param name="Lines">The number of lines from the start of the file that were looked at.</param>
    public sealed record Entry(SyntaxSideColors? Colors, int Lines, bool WholeFile)
    {
        // "No colors" for a prefix can be "over the line limit", so it says nothing about a shorter one.
        internal bool Answers(int lines) => WholeFile || (Colors is null ? lines == Lines : lines <= Lines);
    }

    private sealed record Item(string Id, string Language, Entry Entry, long Bytes);
}
