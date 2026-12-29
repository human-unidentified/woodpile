using System.Diagnostics;
using Woodpile.Git.Running;

namespace Woodpile.Git.Search;

/// <param name="load">Reads an index from the cache file. Null means PathIndexCache.Load.</param>
/// <param name="priorityClass">Priority class of the git processes that build the index.</param>
public sealed class PathIndexBuildCoordinator(
    Func<string, PathIndex?>? load = null,
    ProcessPriorityClass priorityClass = ProcessPriorityClass.BelowNormal)
{
    private readonly Func<string, PathIndex?> _load = load ?? PathIndexCache.Load;
    private readonly ProcessPriorityClass _priorityClass = priorityClass;
    private readonly object _gate = new();
    private readonly Dictionary<string, Slot> _slots = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <param name="cancellationToken">The token of the tab. Cancel it before Release, so a late call cannot bring the index back.</param>
    public PathIndex GetOrLoad(string commonDir, string cachePath, CancellationToken cancellationToken = default) =>
        GetOrAddSlot(commonDir, cancellationToken).GetIndex(_load, cachePath);

    /// <summary>Drops the index from memory. The file in the cache stays. Call it when the last tab of the repository closes.</summary>
    public void Release(string commonDir)
    {
        var key = NormalizeKey(commonDir);
        lock (_gate)
        {
            _slots.Remove(key);
        }
    }

    public async Task BuildAsync(
        string commonDir,
        GitRunner runner,
        string repoPath,
        string cachePath,
        Action<int, int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var slot = GetOrAddSlot(commonDir, cancellationToken);
        await slot.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            slot.Builder ??= new PathIndexBuilder(runner, _priorityClass);
            await slot.Builder.BuildAsync(repoPath, slot.GetIndex(_load, cachePath), cachePath, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            slot.Gate.Release();
        }
    }

    private Slot GetOrAddSlot(string commonDir, CancellationToken cancellationToken)
    {
        var key = NormalizeKey(commonDir);
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_slots.TryGetValue(key, out var slot))
            {
                slot = new Slot();
                _slots[key] = slot;
            }

            return slot;
        }
    }

    private static string NormalizeKey(string commonDir) =>
        Path.GetFullPath(commonDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private sealed class Slot
    {
        private readonly object _loadGate = new();
        private PathIndex? _index;

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public PathIndexBuilder? Builder { get; set; }

        // Not under the gate of the coordinator: the UI thread takes that one in Release, and a load can take 300 ms.
        public PathIndex GetIndex(Func<string, PathIndex?> load, string cachePath)
        {
            lock (_loadGate)
            {
                return _index ??= load(cachePath) ?? new PathIndex();
            }
        }
    }
}
