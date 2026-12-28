using Woodpile.Git.Model;
using Woodpile.Platform.Text;

namespace Woodpile.Git.Search;

public sealed class HistoryIndex
{
    private readonly CompactCommitStore _store = new();
    private readonly object _gate = new();
    private Dictionary<string, int>? _shaLookup;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _store.Count;
            }
        }
    }

    public void AddBatch(IReadOnlyList<Commit> commits)
    {
        lock (_gate)
        {
            foreach (var commit in commits)
            {
                if (_shaLookup is not null)
                {
                    _shaLookup[commit.Sha] = _store.Count;
                }

                _store.Add(commit.Sha, commit.AuthorName, commit.AuthorDate.ToUnixTimeSeconds(), commit.Subject, commit.Parents);
            }
        }
    }

    public string GetSha(int index)
    {
        lock (_gate)
        {
            return _store.GetSha(index);
        }
    }

    public ParentShas GetParents(int index)
    {
        lock (_gate)
        {
            return _store.GetParents(index);
        }
    }

    public string GetShortSha(int index, int length = ShaText.ShortLength)
    {
        lock (_gate)
        {
            return _store.GetShortSha(index, length);
        }
    }

    public string GetSubject(int index)
    {
        lock (_gate)
        {
            return _store.GetSubject(index);
        }
    }

    public string GetAuthor(int index)
    {
        lock (_gate)
        {
            return _store.GetAuthor(index);
        }
    }

    public DateTimeOffset GetDate(int index)
    {
        lock (_gate)
        {
            return _store.GetDate(index);
        }
    }

    public int IndexOfSha(string shaHex)
    {
        lock (_gate)
        {
            EnsureLookup();
            return _shaLookup!.TryGetValue(shaHex, out var index) ? index : -1;
        }
    }

    public int TryGetIndex(string shaHex)
    {
        if (string.IsNullOrWhiteSpace(shaHex) || shaHex.Length != 40)
        {
            return -1;
        }

        return IndexOfSha(shaHex.Trim());
    }

    public IReadOnlyList<string> GetAuthors()
    {
        lock (_gate)
        {
            return _store.GetAuthors();
        }
    }

    public IReadOnlyList<int> Filter(HistoryFilter filter, CancellationToken cancellationToken = default) =>
        Filter(filter, TimeZoneInfo.Local, cancellationToken);

    public IReadOnlyList<int> Filter(HistoryFilter filter, TimeZoneInfo timeZone, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        var count = Count;
        return FilterRange(filter, 0, count, timeZone, cancellationToken);
    }

    public IReadOnlyList<int> FilterRange(
        HistoryFilter filter,
        int startIndex,
        int endIndex,
        CancellationToken cancellationToken = default) =>
        FilterRange(filter, startIndex, endIndex, TimeZoneInfo.Local, cancellationToken);

    public IReadOnlyList<int> FilterRange(
        HistoryFilter filter,
        int startIndex,
        int endIndex,
        TimeZoneInfo timeZone,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        cancellationToken.ThrowIfCancellationRequested();
        var result = new List<int>();
        var authors = filter.Authors.Count == 0
            ? null
            : new HashSet<string>(filter.Authors, StringComparer.OrdinalIgnoreCase);
        var hasDateRange = filter.From is not null || filter.To is not null;
        lock (_gate)
        {
            var start = Math.Clamp(startIndex, 0, _store.Count);
            var end = Math.Clamp(endIndex, start, _store.Count);
            for (var index = start; index < end; index++)
            {
                if (((index - start) & 1023) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                if (authors is not null && !authors.Contains(_store.GetAuthor(index)))
                {
                    continue;
                }

                if (hasDateRange)
                {
                    var localDate = DateOnly.FromDateTime(
                        TimeZoneInfo.ConvertTime(_store.GetDate(index), timeZone).DateTime);
                    if (filter.From is { } from && localDate < from)
                    {
                        continue;
                    }

                    if (filter.To is { } to && localDate > to)
                    {
                        continue;
                    }
                }

                result.Add(index);
            }
        }

        return result;
    }

    public IReadOnlyList<int> SearchMetadata(SearchQuery query, CancellationToken cancellationToken = default)
    {
        var result = new List<int>();
        if (query.IsEmpty || query.Field == SearchField.File)
        {
            return result;
        }

        lock (_gate)
        {
            var count = _store.Count;
            for (var index = 0; index < count; index++)
            {
                if ((index & 1023) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var sha = _store.GetSha(index);
                var match = query.Field switch
                {
                    SearchField.Author => _store.GetAuthor(index).Contains(query.Text, StringComparison.OrdinalIgnoreCase),
                    SearchField.Message => _store.GetSubject(index).Contains(query.Text, StringComparison.OrdinalIgnoreCase),
                    SearchField.Sha => sha.StartsWith(query.Text, StringComparison.OrdinalIgnoreCase),
                    _ => _store.GetSubject(index).Contains(query.Text, StringComparison.OrdinalIgnoreCase)
                        || _store.GetAuthor(index).Contains(query.Text, StringComparison.OrdinalIgnoreCase)
                        || sha.StartsWith(query.Text, StringComparison.OrdinalIgnoreCase),
                };
                if (match)
                {
                    result.Add(index);
                }
            }
        }

        return result;
    }

    private void EnsureLookup()
    {
        if (_shaLookup is not null)
        {
            return;
        }

        _shaLookup = new Dictionary<string, int>(_store.Count, StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < _store.Count; index++)
        {
            _shaLookup[_store.GetSha(index)] = index;
        }
    }
}
