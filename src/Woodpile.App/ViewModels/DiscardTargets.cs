namespace Woodpile.App.ViewModels;

public static class DiscardTargets
{
    /// <summary>The paths of all tracked changes. A rename has two.</summary>
    public static IReadOnlyList<string> ForAll(IEnumerable<FileChangeItem> changes) =>
        changes
            .Where(item => item.Status != '?')
            .SelectMany(item => item.Status == 'R' && item.OldPath is { } oldPath ? [item.Path, oldPath] : new[] { item.Path })
            .Distinct(StringComparer.Ordinal)
            .ToList();
}
