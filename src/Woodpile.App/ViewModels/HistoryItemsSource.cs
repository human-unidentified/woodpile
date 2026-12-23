using System.Collections;
using System.Collections.Specialized;
using Woodpile.Git.Graph;
using Woodpile.Git.Model;
using Woodpile.Git.Search;

namespace Woodpile.App.ViewModels;

public sealed class HistoryItemsSource : IList, INotifyCollectionChanged
{
    private readonly HistoryIndex _index;
    private readonly List<GraphRow> _graphRows = new();
    private string? _headSha;
    private IReadOnlyDictionary<string, IReadOnlyList<RefBadge>> _labelsBySha;
    private readonly HistoryColumnWidths _columns;
    private IReadOnlySet<string> _unpushedShas;

    public HistoryItemsSource(
        HistoryIndex index,
        string? headSha,
        IReadOnlyDictionary<string, IReadOnlyList<RefBadge>> labelsBySha,
        HistoryColumnWidths columns,
        IReadOnlySet<string> unpushedShas)
    {
        _index = index;
        _headSha = headSha;
        _labelsBySha = labelsBySha;
        _columns = columns;
        _unpushedShas = unpushedShas;
    }

    /// <summary>Rows that the list reads from now on have the new labels. The list keeps the rows that it already read.</summary>
    public void UpdateLabels(
        string? headSha,
        IReadOnlyDictionary<string, IReadOnlyList<RefBadge>> labelsBySha,
        IReadOnlySet<string> unpushedShas)
    {
        _headSha = headSha;
        _labelsBySha = labelsBySha;
        _unpushedShas = unpushedShas;
    }

    public HistoryIndex Index => _index;

    public string? HeadSha => _headSha;

    public IReadOnlyDictionary<string, IReadOnlyList<RefBadge>> LabelsBySha => _labelsBySha;

    public HistoryColumnWidths Columns => _columns;

    public IReadOnlySet<string> UnpushedShas => _unpushedShas;

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public int Count => _index.Count;

    public bool IsFixedSize => true;

    public bool IsReadOnly => true;

    public bool IsSynchronized => false;

    public object SyncRoot => this;

    public object? this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_index.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return CreateRow(index, includeGraph: true);
        }
        set => throw new NotSupportedException();
    }

    public HistoryRow CreateRow(int index, bool includeGraph)
    {
        var graph = includeGraph && index < _graphRows.Count ? _graphRows[index] : null;
        var sha = _index.GetSha(index);
        var isHead = _headSha is not null && string.Equals(sha, _headSha, StringComparison.OrdinalIgnoreCase);
        var labels = _labelsBySha.TryGetValue(sha, out var found) ? found : [];
        return new HistoryRow(
            _index.GetSubject(index),
            _index.GetAuthor(index),
            RelativeDateFormatter.Format(_index.GetDate(index), DateTimeOffset.Now),
            sha,
            _index.GetShortSha(index, 7),
            graph,
            isHead,
            labels,
            _columns,
            _index.GetParents(index),
            _unpushedShas.Contains(sha));
    }

    public void AddBatch(IReadOnlyList<Commit> commits, IReadOnlyList<GraphRow> graphRows)
    {
        var startIndex = _index.Count;
        _index.AddBatch(commits);
        _graphRows.AddRange(graphRows);

        var addedCount = _index.Count - startIndex;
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

    public int IndexOfSha(string sha) => _index.IndexOfSha(sha);

    public IEnumerator GetEnumerator()
    {
        for (var i = 0; i < _index.Count; i++)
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

        return _index.IndexOfSha(row.Sha);
    }

    public void CopyTo(Array array, int index)
    {
        for (var i = 0; i < _index.Count; i++)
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
