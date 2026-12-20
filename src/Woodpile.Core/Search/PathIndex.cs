using System.IO;
using System.Text;

namespace Woodpile.Core.Search;

public sealed class PathIndex
{
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _pathIds = new(StringComparer.Ordinal);
    private readonly List<string> _paths = [];
    private readonly Dictionary<string, int> _commitIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _commitShas = [];
    private readonly List<int[]> _pathIdsByCommit = [];
    private readonly SortedSet<string> _refTips = new(StringComparer.Ordinal);
    private bool _isComplete;

    public bool IsComplete
    {
        get
        {
            lock (_gate)
            {
                return _isComplete;
            }
        }
    }

    public int CommitCount
    {
        get
        {
            lock (_gate)
            {
                return _commitShas.Count;
            }
        }
    }

    public int PathCount
    {
        get
        {
            lock (_gate)
            {
                return _paths.Count;
            }
        }
    }

    public bool ContainsCommit(string sha)
    {
        lock (_gate)
        {
            return _commitIds.ContainsKey(sha);
        }
    }

    public void AddCommit(string sha, IReadOnlyList<string> paths)
    {
        if (string.IsNullOrWhiteSpace(sha))
        {
            return;
        }

        lock (_gate)
        {
            if (_commitIds.ContainsKey(sha))
            {
                return;
            }

            var ids = new int[paths.Count];
            for (var i = 0; i < paths.Count; i++)
            {
                var path = paths[i];
                if (!_pathIds.TryGetValue(path, out var id))
                {
                    id = _paths.Count;
                    _paths.Add(path);
                    _pathIds[path] = id;
                }

                ids[i] = id;
            }

            _commitIds[sha] = _commitShas.Count;
            _commitShas.Add(sha);
            _pathIdsByCommit.Add(ids);
        }
    }

    public IReadOnlyList<string> Search(string substring, CancellationToken cancellationToken = default)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(substring))
        {
            return result;
        }

        lock (_gate)
        {
            var matchingIds = new HashSet<int>();
            for (var id = 0; id < _paths.Count; id++)
            {
                if ((id & 4095) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                if (_paths[id].Contains(substring, StringComparison.OrdinalIgnoreCase))
                {
                    matchingIds.Add(id);
                }
            }

            if (matchingIds.Count == 0)
            {
                return result;
            }

            for (var commit = 0; commit < _commitShas.Count; commit++)
            {
                if ((commit & 1023) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                foreach (var pathId in _pathIdsByCommit[commit])
                {
                    if (matchingIds.Contains(pathId))
                    {
                        result.Add(_commitShas[commit]);
                        break;
                    }
                }
            }
        }

        return result;
    }

    internal void SetComplete(bool value)
    {
        lock (_gate)
        {
            _isComplete = value;
        }
    }

    internal IReadOnlyList<string> GetRefTips()
    {
        lock (_gate)
        {
            return _refTips.ToArray();
        }
    }

    internal void SetRefTips(IEnumerable<string> tips)
    {
        lock (_gate)
        {
            _refTips.Clear();
            foreach (var tip in tips)
            {
                if (IsFullSha(tip))
                {
                    _refTips.Add(tip.ToLowerInvariant());
                }
            }
        }
    }

    private static bool IsFullSha(string value)
    {
        if (value.Length != 40)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!Uri.IsHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    internal void WriteTo(BinaryWriter writer)
    {
        lock (_gate)
        {
            writer.Write(_paths.Count);
            foreach (var path in _paths)
            {
                var bytes = Encoding.UTF8.GetBytes(path);
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }

            writer.Write(_commitShas.Count);
            for (var i = 0; i < _commitShas.Count; i++)
            {
                var shaBytes = Convert.FromHexString(_commitShas[i]);
                writer.Write(shaBytes);
                var ids = _pathIdsByCommit[i];
                writer.Write(ids.Length);
                foreach (var id in ids)
                {
                    writer.Write(id);
                }
            }

            writer.Write(_refTips.Count);
            foreach (var tip in _refTips)
            {
                writer.Write(Convert.FromHexString(tip));
            }
        }
    }

    internal static PathIndex ReadFrom(BinaryReader reader)
    {
        var index = new PathIndex();
        var pathCount = reader.ReadInt32();
        if (pathCount < 0 || pathCount > 5_000_000)
        {
            throw new InvalidDataException("Invalid path count in path index.");
        }

        for (var i = 0; i < pathCount; i++)
        {
            var length = reader.ReadInt32();
            if (length < 0 || length > 1_000_000)
            {
                throw new InvalidDataException("Invalid path length in path index.");
            }

            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
            {
                throw new InvalidDataException("Truncated path index.");
            }

            var path = Encoding.UTF8.GetString(bytes);
            index._pathIds[path] = index._paths.Count;
            index._paths.Add(path);
        }

        var commitCount = reader.ReadInt32();
        if (commitCount < 0 || commitCount > 50_000_000)
        {
            throw new InvalidDataException("Invalid commit count in path index.");
        }

        for (var i = 0; i < commitCount; i++)
        {
            var shaBytes = reader.ReadBytes(20);
            if (shaBytes.Length != 20)
            {
                throw new InvalidDataException("Truncated SHA in path index.");
            }

            var sha = Convert.ToHexString(shaBytes).ToLowerInvariant();
            var idsCount = reader.ReadInt32();
            if (idsCount < 0 || idsCount > pathCount)
            {
                throw new InvalidDataException("Invalid commit path count in path index.");
            }

            var ids = new int[idsCount];
            for (var j = 0; j < idsCount; j++)
            {
                var id = reader.ReadInt32();
                if (id < 0 || id >= pathCount)
                {
                    throw new InvalidDataException("Invalid path id in path index.");
                }

                ids[j] = id;
            }

            index._commitIds[sha] = index._commitShas.Count;
            index._commitShas.Add(sha);
            index._pathIdsByCommit.Add(ids);
        }

        var tipCount = reader.ReadInt32();
        if (tipCount < 0 || tipCount > 5_000_000)
        {
            throw new InvalidDataException("Invalid ref tip count in path index.");
        }

        for (var i = 0; i < tipCount; i++)
        {
            var tipBytes = reader.ReadBytes(20);
            if (tipBytes.Length != 20)
            {
                throw new InvalidDataException("Truncated ref tip in path index.");
            }

            index._refTips.Add(Convert.ToHexString(tipBytes).ToLowerInvariant());
        }

        return index;
    }
}
