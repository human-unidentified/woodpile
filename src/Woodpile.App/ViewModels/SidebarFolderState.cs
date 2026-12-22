using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

/// <summary>The sidebar folders whose state differs from <see cref="RefTreeBuilder.DefaultExpanded"/>.</summary>
public sealed class SidebarFolderState
{
    public const int MaxKeys = 1000;

    // The oldest change is first.
    private readonly List<string> _order = [];
    private readonly Dictionary<string, bool> _expanded = new(StringComparer.Ordinal);

    public SidebarFolderState(Settings.SidebarFolderSettings saved)
    {
        foreach (var key in saved.Expanded ?? [])
        {
            Set(key, true);
        }

        foreach (var key in saved.Collapsed ?? [])
        {
            Set(key, false);
        }
    }

    private SidebarFolderState(SidebarFolderState source)
    {
        _order.AddRange(source._order);
        _expanded = new Dictionary<string, bool>(source._expanded, StringComparer.Ordinal);
    }

    public bool? Saved(string key) => _expanded.TryGetValue(key, out var expanded) ? expanded : null;

    public bool IsExpanded(string key) => Saved(key) ?? DefaultExpanded(key) ?? false;

    public bool Set(string key, bool expanded)
    {
        if (!Change(key, expanded))
        {
            return false;
        }

        if (_order.Count > MaxKeys)
        {
            _expanded.Remove(_order[0]);
            _order.RemoveAt(0);
        }

        return true;
    }

    // No limit here: a dropped key would close a folder right after "Expand all". ToSettings applies the limit.
    public bool SetAll(IEnumerable<string> keys, bool expanded)
    {
        var changed = false;
        // The deepest first, so the limit drops inner folders before their parents.
        foreach (var key in keys.OrderByDescending(key => key.Count(c => c == '/')))
        {
            changed |= Change(key, expanded);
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

    public void Prune(IReadOnlySet<string> existingKeys)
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
            Expanded = newest.Where(key => _expanded[key]).ToList(),
            Collapsed = newest.Where(key => !_expanded[key]).ToList(),
        };
    }

    private bool Change(string key, bool expanded)
    {
        if (DefaultExpanded(key) is not { } byDefault || IsExpanded(key) == expanded)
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

    private static bool? DefaultExpanded(string key)
    {
        var slash = key.IndexOf('/');
        RefTreeSection? section = slash < 0 ? null : key[..slash] switch
        {
            "heads" => RefTreeSection.Heads,
            "remotes" => RefTreeSection.Remotes,
            "tags" => RefTreeSection.Tags,
            _ => null,
        };
        return section is { } known ? RefTreeBuilder.DefaultExpanded(known, key[(slash + 1)..]) : null;
    }
}
