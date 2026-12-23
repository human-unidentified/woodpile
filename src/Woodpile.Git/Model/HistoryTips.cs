namespace Woodpile.Git.Model;

/// <summary>The commits that the history starts from. The same tips give the same rows.</summary>
public sealed class HistoryTips
{
    private readonly bool _allBranches;
    private readonly string _shallowStamp;
    private readonly HashSet<string> _shas;

    private HistoryTips(bool allBranches, string shallowStamp, HashSet<string> shas)
    {
        _allBranches = allBranches;
        _shallowStamp = shallowStamp;
        _shas = shas;
    }

    /// <param name="shallowStamp">Changes when a fetch moves the end of a shallow history.</param>
    /// <returns>Null when the tips are not known.</returns>
    public static HistoryTips? Create(bool allBranches, IReadOnlyList<RefInfo> refs, string? headSha, string shallowStamp)
    {
        if (string.IsNullOrEmpty(headSha))
        {
            return null;
        }

        var shas = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { headSha };
        if (allBranches)
        {
            foreach (var reference in refs)
            {
                shas.Add(reference.TargetSha);
            }
        }
        else if (refs.FirstOrDefault(reference => reference.IsCurrent) is { } current
            && HistoryScope.FindUpstream(refs, current) is { } upstream)
        {
            shas.Add(upstream.TargetSha);
        }

        return new HistoryTips(allBranches, shallowStamp, shas);
    }

    public static bool NeedsReload(HistoryTips? loaded, HistoryTips? current) =>
        loaded is null
        || current is null
        || loaded._allBranches != current._allBranches
        || loaded._shallowStamp != current._shallowStamp
        || !loaded._shas.SetEquals(current._shas);
}
