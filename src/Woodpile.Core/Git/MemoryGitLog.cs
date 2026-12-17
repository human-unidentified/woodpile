namespace Woodpile.Core.Git;

public sealed class MemoryGitLog : IGitLog
{
    private readonly List<GitLogEntry> _entries = new();
    private readonly object _gate = new();

    public IReadOnlyList<GitLogEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }
    }

    public void Log(GitLogEntry entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
        }
    }
}
