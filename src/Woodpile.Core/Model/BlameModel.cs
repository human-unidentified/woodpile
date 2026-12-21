namespace Woodpile.Core.Model;

/// <summary>
/// The answer of blame for every line of a file. Lines are 0-based here, entries from git are 1-based.
/// Not thread-safe: change it only on the thread that shows it.
/// </summary>
public sealed class BlameModel
{
    private readonly List<BlameCommit> _commits = [];
    private readonly Dictionary<string, int> _commitIndexBySha = new(StringComparer.Ordinal);
    private readonly int[] _commitIndexByLine;
    private readonly int[] _sourceLineByLine;
    private List<BlameGroup>? _groups;

    public BlameModel(int lineCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lineCount);
        LineCount = lineCount;
        _commitIndexByLine = new int[lineCount];
        _sourceLineByLine = new int[lineCount];
        Array.Fill(_commitIndexByLine, -1);
    }

    public event EventHandler? Changed;

    public int LineCount { get; }

    public int AnnotatedLineCount { get; private set; }

    public IReadOnlyList<BlameCommit> Commits => _commits;

    public IReadOnlyList<BlameGroup> Groups => _groups ??= BuildGroups();

    public int CommitIndexAt(int line) => _commitIndexByLine[line];

    /// <summary>The line number in the older version of the file (1-based), or 0 when unknown.</summary>
    public int SourceLineAt(int line) => _sourceLineByLine[line];

    public BlameCommit? CommitAt(int line) => _commitIndexByLine[line] is var index and >= 0 ? _commits[index] : null;

    /// <summary>Adds one batch of entries. Lines outside the file are ignored.</summary>
    public void Apply(IEnumerable<BlameEntry> entries)
    {
        var changed = false;
        foreach (var entry in entries)
        {
            if (!_commitIndexBySha.TryGetValue(entry.Commit.Sha, out var commitIndex))
            {
                commitIndex = _commits.Count;
                _commits.Add(entry.Commit);
                _commitIndexBySha.Add(entry.Commit.Sha, commitIndex);
            }

            var first = Math.Max(0, entry.FinalLine - 1);
            var end = Math.Min(LineCount, entry.FinalLine - 1 + entry.LineCount);
            for (var line = first; line < end; line++)
            {
                if (_commitIndexByLine[line] < 0)
                {
                    AnnotatedLineCount++;
                }

                _commitIndexByLine[line] = commitIndex;
                _sourceLineByLine[line] = entry.SourceLine + (line - (entry.FinalLine - 1));
                changed = true;
            }
        }

        if (changed)
        {
            _groups = null;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Index into <see cref="Groups"/> of the group that holds <paramref name="line"/>, or -1.</summary>
    public int GroupIndexOfLine(int line)
    {
        if (line < 0 || line >= LineCount)
        {
            return -1;
        }

        var groups = Groups;
        var low = 0;
        var high = groups.Count - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var group = groups[middle];
            if (line < group.StartLine)
            {
                high = middle - 1;
            }
            else if (line >= group.EndLine)
            {
                low = middle + 1;
            }
            else
            {
                return middle;
            }
        }

        return -1;
    }

    private List<BlameGroup> BuildGroups()
    {
        var groups = new List<BlameGroup>();
        var start = 0;
        for (var line = 1; line <= LineCount; line++)
        {
            if (line == LineCount || _commitIndexByLine[line] != _commitIndexByLine[start])
            {
                groups.Add(new BlameGroup(start, line - start, _commitIndexByLine[start]));
                start = line;
            }
        }

        return groups;
    }
}
