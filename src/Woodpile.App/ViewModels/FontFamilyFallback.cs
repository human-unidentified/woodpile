namespace Woodpile.App.ViewModels;

public static class FontFamilyFallback
{
    public static IReadOnlyList<string> Split(string? family)
    {
        if (string.IsNullOrWhiteSpace(family))
        {
            return [];
        }

        var names = new List<string>();
        foreach (var part in family.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = part.Trim().Trim('\'', '"');
            if (name.Length > 0 && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                names.Add(name);
            }
        }

        return names;
    }

    public static string Resolve(string? preferred, string fallback, Func<string, bool> canLoad)
    {
        var preferredNames = Split(preferred);
        if (preferredNames.Any(canLoad))
        {
            return string.Join(", ", preferredNames);
        }

        var fallbackNames = Split(fallback);
        if (fallbackNames.Any(canLoad))
        {
            return string.Join(", ", fallbackNames);
        }

        return string.Empty;
    }
}
