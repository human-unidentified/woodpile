using System.Collections;
using Woodpile.Core.Spike;

namespace Woodpile.App.ViewModels;

public sealed class HistoryItemsSource : IList
{
    private readonly CompactCommitStore _store;

    public HistoryItemsSource(CompactCommitStore store)
    {
        _store = store;
    }

    public int Count => _store.Count;

    public bool IsFixedSize => true;

    public bool IsReadOnly => true;

    public bool IsSynchronized => false;

    public object SyncRoot => this;

    public object? this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_store.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return new HistoryRow(
                _store.GetSubject(index),
                _store.GetAuthor(index),
                _store.GetDateText(index),
                _store.GetShortSha(index));
        }
        set => throw new NotSupportedException();
    }

    public IEnumerator GetEnumerator()
    {
        for (var i = 0; i < _store.Count; i++)
        {
            yield return this[i];
        }
    }

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public int IndexOf(object? value)
    {
        if (value is not HistoryRow row)
        {
            return -1;
        }

        for (var i = 0; i < _store.Count; i++)
        {
            if (Equals(this[i], row))
            {
                return i;
            }
        }

        return -1;
    }

    public void CopyTo(Array array, int index)
    {
        for (var i = 0; i < _store.Count; i++)
        {
            array.SetValue(this[i], index + i);
        }
    }

    public int Add(object? value) => throw new NotSupportedException();

    public void Clear() => throw new NotSupportedException();

    public void Insert(int index, object? value) => throw new NotSupportedException();

    public void Remove(object? value) => throw new NotSupportedException();

    public void RemoveAt(int index) => throw new NotSupportedException();
}
