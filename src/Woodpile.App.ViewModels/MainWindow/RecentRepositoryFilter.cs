namespace Woodpile.App.ViewModels;

internal static class RecentRepositoryFilter
{
    public static IReadOnlyList<RecentRepositoryRow> Apply(IReadOnlyList<RecentRepositoryRow> rows, string? text)
    {
        var words = (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return rows.Where(row => words.All(word => Contains(row.Name, word) || Contains(row.Path, word))).ToList();
    }

    private static bool Contains(string value, string word) => value.Contains(word, StringComparison.OrdinalIgnoreCase);
}
