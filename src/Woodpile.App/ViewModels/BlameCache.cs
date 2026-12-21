namespace Woodpile.App.ViewModels;

/// <summary>Keeps the last finished results. The least recently used result goes out first.</summary>
public sealed class BlameCache
{
    public const int Capacity = 8;

    private readonly LinkedList<(BlameCacheKey Key, BlameResult Result)> _items = new();

    public int Count => _items.Count;

    public bool TryGet(BlameCacheKey key, out BlameResult result)
    {
        for (var node = _items.First; node is not null; node = node.Next)
        {
            if (node.Value.Key == key)
            {
                _items.Remove(node);
                _items.AddFirst(node);
                result = node.Value.Result;
                return true;
            }
        }

        result = null!;
        return false;
    }

    public void Add(BlameCacheKey key, BlameResult result)
    {
        for (var node = _items.First; node is not null; node = node.Next)
        {
            if (node.Value.Key == key)
            {
                _items.Remove(node);
                break;
            }
        }

        _items.AddFirst((key, result));
        while (_items.Count > Capacity)
        {
            _items.RemoveLast();
        }
    }
}
