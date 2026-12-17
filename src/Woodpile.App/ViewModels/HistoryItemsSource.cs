using System.Collections;
using System.Collections.Specialized;
using Woodpile.Core.Model;
using Woodpile.Core.Spike;

namespace Woodpile.App.ViewModels;

public sealed class HistoryItemsSource : IList, INotifyCollectionChanged
{
    private readonly CompactCommitStore _store;

    public HistoryItemsSource(CompactCommitStore store)
    {
        _store = store;
    }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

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
                RelativeDateFormatter.Format(_store.GetDate(index), DateTimeOffset.Now),
                _store.GetShortSha(index, 7));
        }
        set => throw new NotSupportedException();
    }

    public void AddBatch(IReadOnlyList<Commit> commits)
    {
        var startIndex = _store.Count;
        for (var i = 0; i < commits.Count; i++)
        {
            var commit = commits[i];
            _store.Add(commit.Sha, commit.AuthorName, commit.AuthorDate.ToUnixTimeSeconds(), commit.Subject);
        }

        var addedCount = _store.Count - startIndex;
        if (addedCount > 0)
        {
            CollectionChanged?.Invoke(
                this,
                new NotifyCollectionChangedEventArgs(
                    NotifyCollectionChangedAction.Add,
                    new object?[addedCount],
                    startIndex));
        }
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
