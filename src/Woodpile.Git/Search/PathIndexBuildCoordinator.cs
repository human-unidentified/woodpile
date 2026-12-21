using Woodpile.Git.Running;

namespace Woodpile.Git.Search;

public sealed class PathIndexBuildCoordinator
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Slot> _slots = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public PathIndex GetOrLoad(string commonDir, string cachePath)
    {
        var key = NormalizeKey(commonDir);
        lock (_gate)
        {
            return GetOrAddSlot(key, cachePath).Index;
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
        var key = NormalizeKey(commonDir);
        Slot slot;
        lock (_gate)
        {
            slot = GetOrAddSlot(key, cachePath);
        }

        await slot.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            slot.Builder ??= new PathIndexBuilder(runner);
            await slot.Builder.BuildAsync(repoPath, slot.Index, cachePath, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            slot.Gate.Release();
        }
    }

    private Slot GetOrAddSlot(string key, string cachePath)
    {
        if (!_slots.TryGetValue(key, out var slot))
        {
            var cached = PathIndexCache.Load(cachePath);
            slot = new Slot(cached ?? new PathIndex());
            _slots[key] = slot;
        }

        return slot;
    }

    private static string NormalizeKey(string commonDir) =>
        Path.GetFullPath(commonDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private sealed class Slot
    {
        public Slot(PathIndex index)
        {
            Index = index;
        }

        public PathIndex Index { get; }

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public PathIndexBuilder? Builder { get; set; }
    }
}
