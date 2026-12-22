using System.Collections;
using System.Collections.Specialized;

namespace Woodpile.App.ViewModels;

/// <summary>
/// The visible rows of the file tree. Every change raises one event, so the list does not
/// redraw once per row.
/// </summary>
public sealed class RepoTreeRowsSource : IList, INotifyCollectionChanged
{
    private readonly List<RepoTreeRow> _rows = [];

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

    public RepoTreeRow RowAt(int index) => _rows[index];

    public int IndexOf(RepoTreeRow row) => _rows.IndexOf(row);

    public IReadOnlyList<RepoTreeRow> Snapshot() => _rows.ToArray();

    public void InsertRange(int index, IReadOnlyList<RepoTreeRow> rows)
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

    public void Replace(IReadOnlyList<RepoTreeRow> rows)
    {
        _rows.Clear();
        _rows.AddRange(rows);
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>Drops the rows without an event. The window is gone and nothing listens.</summary>
    public void Release()
    {
        _rows.Clear();
        CollectionChanged = null;
    }

    public IEnumerator GetEnumerator() => _rows.GetEnumerator();

    public bool Contains(object? value) => value is RepoTreeRow row && _rows.Contains(row);

    public int IndexOf(object? value) => value is RepoTreeRow row ? _rows.IndexOf(row) : -1;

    public void CopyTo(Array array, int index) => ((ICollection)_rows).CopyTo(array, index);

    public int Add(object? value) => throw new NotSupportedException();

    public void Clear() => throw new NotSupportedException();

    public void Insert(int index, object? value) => throw new NotSupportedException();

    public void Remove(object? value) => throw new NotSupportedException();

    public void RemoveAt(int index) => throw new NotSupportedException();
}
