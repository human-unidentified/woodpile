using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

/// <summary>The sidebar folders whose state differs from <see cref="RefTreeBuilder.DefaultExpanded"/>.</summary>
public sealed class SidebarFolderState
{
    public const int MaxKeys = 1000;

    // The oldest change is first.
    private readonly List<SidebarFolderKey> _order = [];
    private readonly Dictionary<SidebarFolderKey, bool> _expanded = new();

    public SidebarFolderState(Settings.SidebarFolderSettings saved)
    {
        foreach (var key in saved.Expanded ?? [])
        {
            if (SidebarFolderKey.TryParse(key, out var folder))
            {
                Set(folder, true);
            }
        }

        foreach (var key in saved.Collapsed ?? [])
        {
            if (SidebarFolderKey.TryParse(key, out var folder))
            {
                Set(folder, false);
            }
        }
    }

    private SidebarFolderState(SidebarFolderState source)
    {
        _order.AddRange(source._order);
        _expanded = new Dictionary<SidebarFolderKey, bool>(source._expanded);
    }

    public bool? Saved(SidebarFolderKey key) => _expanded.TryGetValue(key, out var expanded) ? expanded : null;

    public bool IsExpanded(SidebarFolderKey key) => Saved(key) ?? DefaultExpanded(key);

    public bool SetAll(IEnumerable<SidebarFolderKey> keys, bool expanded)
    {
        var changed = false;
        // The deepest first, so the limit drops inner folders before their parents.
        foreach (var key in keys.OrderByDescending(key => key.Path.Count(c => c == '/')))
        {
            changed |= Set(key, expanded);
        }

        return changed;
    }

    public bool ExpandFoldersOf(string name, RefTreeSection section)
    {
        var changed = false;
        foreach (var key in RefTreeBuilder.FolderKeysOf(name, section))
        {
            changed |= Set(key, true);
        }

        return changed;
    }

    public void Prune(IReadOnlySet<SidebarFolderKey> existingKeys)
    {
        foreach (var key in _order.Where(key => !existingKeys.Contains(key)).ToList())
        {
            _expanded.Remove(key);
            _order.Remove(key);
        }
    }

    public SidebarFolderState Clone() => new(this);

    public Settings.SidebarFolderSettings ToSettings()
    {
        var newest = _order.TakeLast(MaxKeys).ToList();
        return new()
        {
            Expanded = newest.Where(key => _expanded[key]).Select(key => key.Format()).ToList(),
            Collapsed = newest.Where(key => !_expanded[key]).Select(key => key.Format()).ToList(),
        };
    }

    // No limit here: a dropped key would open or close a folder on the screen. ToSettings applies the limit.
    public bool Set(SidebarFolderKey key, bool expanded)
    {
        var byDefault = DefaultExpanded(key);
        if (IsExpanded(key) == expanded)
        {
            return false;
        }

        if (_expanded.Remove(key))
        {
            _order.Remove(key);
        }

        if (expanded != byDefault)
        {
            _expanded.Add(key, expanded);
            _order.Add(key);
        }

        return true;
    }

    private static bool DefaultExpanded(SidebarFolderKey key) =>
        RefTreeBuilder.DefaultExpanded(key.Section, key.Path);
}
