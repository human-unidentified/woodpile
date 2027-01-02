using System.Collections;
using System.Collections.Specialized;
using Woodpile.Git.Search;

namespace Woodpile.App.ViewModels;

public sealed class SearchResultsSource : IList, INotifyCollectionChanged
{
    private readonly HistoryItemsSource _fullSource;
    private readonly List<int> _indices = [];
    private readonly HashSet<int> _seen = [];

    public SearchResultsSource(HistoryItemsSource fullSource)
    {
        _fullSource = fullSource;
    }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public HistoryIndex Index => _fullSource.Index;

    public int Count => _indices.Count;

    public bool IsFixedSize => true;

    public bool IsReadOnly => true;

    public bool IsSynchronized => false;

    public object SyncRoot => this;

    public object? this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_indices.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return _fullSource.CreateRow(_indices[index], includeGraph: false);
        }
        set => throw new NotSupportedException();
    }

    public void AddIndex(int index)
    {
        if (!_seen.Add(index))
        {
            return;
        }

        var position = _indices.Count;
        _indices.Add(index);
        CollectionChanged?.Invoke(
            this,
            new NotifyCollectionChangedEventArgs(
                NotifyCollectionChangedAction.Add,
                new object?[1],
                position));
    }

    public void AddIndices(IReadOnlyList<int> indices)
    {
        var added = new List<int>(indices.Count);
        foreach (var index in indices)
        {
            if (_seen.Add(index))
            {
                added.Add(index);
            }
        }

        if (added.Count == 0)
        {
            return;
        }

        var position = _indices.Count;
        _indices.AddRange(added);
        CollectionChanged?.Invoke(
            this,
            new NotifyCollectionChangedEventArgs(
                NotifyCollectionChangedAction.Add,
                new object?[added.Count],
                position));
    }

    public void ReplaceIndices(IReadOnlyList<int> indices)
    {
        var next = new List<int>(indices.Count);
        var seen = new HashSet<int>();
        foreach (var index in indices)
        {
            if (seen.Add(index))
            {
                next.Add(index);
            }
        }

        _indices.Clear();
        _indices.AddRange(next);
        _seen.Clear();
        foreach (var index in next)
        {
            _seen.Add(index);
        }

        CollectionChanged?.Invoke(
            this,
            new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    public IEnumerator GetEnumerator()
    {
        for (var i = 0; i < _indices.Count; i++)
        {
            yield return this[i];
        }
    }

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public int IndexOf(object? value)
    {
        return value is HistoryRow row ? IndexOfSha(row.Sha) : -1;
    }

    public int IndexOfSha(string sha)
    {
        var fullIndex = _fullSource.IndexOfSha(sha);
        return fullIndex < 0 ? -1 : _indices.IndexOf(fullIndex);
    }

    public void CopyTo(Array array, int index)
    {
        for (var i = 0; i < _indices.Count; i++)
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
