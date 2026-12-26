using Woodpile.Platform.Logging;

namespace Woodpile.Tests.Fixtures;

internal sealed class MemoryCommandLog : ICommandLog
{
    private readonly List<CommandLogEntry> _entries = new();
    private readonly object _gate = new();

    public IReadOnlyList<CommandLogEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }
    }

    public void Log(CommandLogEntry entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
        }
    }
}
