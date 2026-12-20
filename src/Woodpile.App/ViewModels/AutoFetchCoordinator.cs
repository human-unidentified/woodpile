namespace Woodpile.App.ViewModels;

public sealed class AutoFetchCoordinator
{
    private readonly object _gate = new();
    private readonly HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);

    public bool TryBegin(string commonDir)
    {
        lock (_gate)
        {
            return _running.Add(commonDir);
        }
    }

    public void End(string commonDir)
    {
        lock (_gate)
        {
            _running.Remove(commonDir);
        }
    }
}
