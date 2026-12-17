using System.Collections;
using System.Collections.Specialized;
using Woodpile.Core.Graph;
using Woodpile.Core.Model;
using Woodpile.Core.Spike;

namespace Woodpile.App.ViewModels;

public sealed class HistoryItemsSource : IList, INotifyCollectionChanged
{
    private readonly CompactCommitStore _store;
    private readonly List<GraphRow> _graphRows = new();
    private readonly string? _headSha;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<RefBadge>> _labelsBySha;
    private readonly HistoryColumnWidths _columns;
    private readonly IReadOnlySet<string> _unpushedShas;

    public HistoryItemsSource(
        CompactCommitStore store,
        string? headSha,
        IReadOnlyDictionary<string, IReadOnlyList<RefBadge>> labelsBySha,
        HistoryColumnWidths columns,
        IReadOnlySet<string> unpushedShas)
    {
        _store = store;
        _headSha = headSha;
        _labelsBySha = labelsBySha;
        _columns = columns;
        _unpushedShas = unpushedShas;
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

            var graph = index < _graphRows.Count ? _graphRows[index] : null;
            var sha = _store.GetSha(index);
            var isHead = _headSha is not null && string.Equals(sha, _headSha, StringComparison.OrdinalIgnoreCase);
            var labels = _labelsBySha.TryGetValue(sha, out var found) ? found : [];

            return new HistoryRow(
                _store.GetSubject(index),
                _store.GetAuthor(index),
                RelativeDateFormatter.Format(_store.GetDate(index), DateTimeOffset.Now),
                sha,
                _store.GetShortSha(index, 7),
                graph,
                isHead,
                labels,
                _columns,
                _unpushedShas.Contains(sha));
        }
        set => throw new NotSupportedException();
    }

    public void AddBatch(IReadOnlyList<Commit> commits, IReadOnlyList<GraphRow> graphRows)
    {
        var startIndex = _store.Count;
        for (var i = 0; i < commits.Count; i++)
        {
            var commit = commits[i];
            _store.Add(commit.Sha, commit.AuthorName, commit.AuthorDate.ToUnixTimeSeconds(), commit.Subject);
        }

        _graphRows.AddRange(graphRows);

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

    public int IndexOfSha(string sha) => _store.IndexOfSha(sha);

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
