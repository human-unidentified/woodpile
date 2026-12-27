using System.Collections;
using System.Collections.Specialized;

namespace Woodpile.App.ViewModels;

/// <summary>The commits of a file history list. A batch raises one event, so the list does not redraw once per row.</summary>
public sealed class FileHistoryEntriesSource : IList<FileHistoryEntry>, IReadOnlyList<FileHistoryEntry>, IList, INotifyCollectionChanged
{
    private readonly List<FileHistoryEntry> _entries = [];
    private readonly Dictionary<string, int> _indexBySha = new(StringComparer.Ordinal);

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public int Count => _entries.Count;

    public bool IsReadOnly => true;

    public bool IsFixedSize => false;

    public bool IsSynchronized => false;

    public object SyncRoot => this;

    public FileHistoryEntry this[int index]
    {
        get => _entries[index];
        set => throw new NotSupportedException();
    }

    object? IList.this[int index]
    {
        get => _entries[index];
        set => throw new NotSupportedException();
    }

    public void AddRange(IReadOnlyList<FileHistoryEntry> entries)
    {
        if (entries.Count == 0)
        {
            return;
        }

        var source = ReferenceEquals(entries, this) ? _entries.ToArray() : entries;
        var start = _entries.Count;
        var added = new FileHistoryEntry[source.Count];
        for (var i = 0; i < source.Count; i++)
        {
            var entry = source[i];
            _entries.Add(entry);
            added[i] = entry;
            if (entry.Sha.Length > 0 && !_indexBySha.ContainsKey(entry.Sha))
            {
                _indexBySha[entry.Sha] = start + i;
            }
        }

        CollectionChanged?.Invoke(
            this,
            new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, added, start));
    }

    public void Replace(IReadOnlyList<FileHistoryEntry> entries)
    {
        var source = ReferenceEquals(entries, this) ? _entries.ToArray() : entries;
        _entries.Clear();
        _indexBySha.Clear();
        for (var i = 0; i < source.Count; i++)
        {
            var entry = source[i];
            _entries.Add(entry);
            if (entry.Sha.Length > 0 && !_indexBySha.ContainsKey(entry.Sha))
            {
                _indexBySha[entry.Sha] = i;
            }
        }

        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>Drops the entries without an event. The window is gone and nothing listens.</summary>
    public void Release()
    {
        _entries.Clear();
        _indexBySha.Clear();
        CollectionChanged = null;
    }

    public int IndexOfSha(string sha) =>
        string.IsNullOrEmpty(sha)
            ? -1
            : _indexBySha.TryGetValue(sha, out var index) ? index : -1;

    public IEnumerator<FileHistoryEntry> GetEnumerator() => _entries.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Contains(FileHistoryEntry item) => _entries.Contains(item);

    public int IndexOf(FileHistoryEntry item) => _entries.IndexOf(item);

    public void CopyTo(FileHistoryEntry[] array, int arrayIndex) => _entries.CopyTo(array, arrayIndex);

    public void Add(FileHistoryEntry item) => throw new NotSupportedException();

    public void Clear() => throw new NotSupportedException();

    public void Insert(int index, FileHistoryEntry item) => throw new NotSupportedException();

    public bool Remove(FileHistoryEntry item) => throw new NotSupportedException();

    public void RemoveAt(int index) => throw new NotSupportedException();

    int IList.Add(object? value) => throw new NotSupportedException();

    bool IList.Contains(object? value) => value is FileHistoryEntry entry && _entries.Contains(entry);

    int IList.IndexOf(object? value) => value is FileHistoryEntry entry ? _entries.IndexOf(entry) : -1;

    void IList.Insert(int index, object? value) => throw new NotSupportedException();

    void IList.Remove(object? value) => throw new NotSupportedException();

    void ICollection.CopyTo(Array array, int index) => ((ICollection)_entries).CopyTo(array, index);
}
