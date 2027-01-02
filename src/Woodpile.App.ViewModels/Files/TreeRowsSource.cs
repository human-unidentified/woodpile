using System.Collections;
using System.Collections.Specialized;

namespace Woodpile.App.ViewModels;

/// <summary>
/// The visible rows of a tree list. Every change raises one event, so the list does not
/// redraw once per row.
/// </summary>
public sealed class TreeRowsSource<T> : IList, INotifyCollectionChanged
    where T : class, ITreeRow
{
    private readonly List<T> _rows = [];

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public int Count => _rows.Count;

    public bool IsFixedSize => false;

    public bool IsReadOnly => true;

    public bool IsSynchronized => false;

    public object SyncRoot => this;

    public object? this[int index]
    {
        get => _rows[index];
        set => throw new NotSupportedException();
    }

    public T RowAt(int index) => _rows[index];

    public int IndexOfKey(string key) => _rows.FindIndex(row => string.Equals(row.Key, key, StringComparison.Ordinal));

    public int CountBelow(int index)
    {
        var depth = _rows[index].Depth;
        var end = index + 1;
        while (end < _rows.Count && _rows[end].Depth > depth)
        {
            end++;
        }

        return end - index - 1;
    }

    /// <summary>The nearest row above with a smaller depth: the folder of the row.</summary>
    public T? ParentOf(T row)
    {
        for (var i = IndexOf(row) - 1; i >= 0; i--)
        {
            if (_rows[i].Depth < row.Depth)
            {
                return _rows[i];
            }
        }

        return null;
    }

    public void InsertRange(int index, IReadOnlyList<T> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var added = rows.ToArray();
        _rows.InsertRange(index, added);
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, added, index));
    }

    public void RemoveRange(int index, int count)
    {
        if (count <= 0)
        {
            return;
        }

        var removed = _rows.GetRange(index, count);
        _rows.RemoveRange(index, count);
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed, index));
    }

    public void ReplaceAt(int index, T row)
    {
        var old = _rows[index];
        _rows[index] = row;
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Replace, row, old, index));
    }

    public void Replace(IReadOnlyList<T> rows)
    {
        ReplaceSilently(rows);
        NotifyReset();
    }

    internal void ReplaceSilently(IReadOnlyList<T> rows)
    {
        _rows.Clear();
        _rows.AddRange(rows);
    }

    internal void NotifyReset() =>
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));

    /// <summary>Drops the rows without an event. The window is gone and nothing listens.</summary>
    public void Release()
    {
        _rows.Clear();
        CollectionChanged = null;
    }

    public IEnumerator GetEnumerator() => _rows.GetEnumerator();

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public int IndexOf(object? value) => value is T row ? _rows.IndexOf(row) : -1;

    public void CopyTo(Array array, int index) => ((ICollection)_rows).CopyTo(array, index);

    public int Add(object? value) => throw new NotSupportedException();

    public void Clear() => throw new NotSupportedException();

    public void Insert(int index, object? value) => throw new NotSupportedException();

    public void Remove(object? value) => throw new NotSupportedException();

    public void RemoveAt(int index) => throw new NotSupportedException();
}
