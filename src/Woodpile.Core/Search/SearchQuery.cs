namespace Woodpile.Core.Search;

public sealed record SearchQuery(SearchField Field, string Text, string Raw)
{
    public bool IsEmpty => Text.Length == 0;

    public static SearchQuery Parse(string? raw)
    {
        var value = raw ?? string.Empty;
        var trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            return new SearchQuery(SearchField.All, string.Empty, value);
        }

        if (StartsWithPrefix(trimmed, "author:", out var rest))
        {
            return new SearchQuery(SearchField.Author, rest.Trim(), value);
        }

        if (StartsWithPrefix(trimmed, "msg:", out rest))
        {
            return new SearchQuery(SearchField.Message, rest.Trim(), value);
        }

        if (StartsWithPrefix(trimmed, "sha:", out rest))
        {
            return new SearchQuery(SearchField.Sha, rest.Trim(), value);
        }

        if (StartsWithPrefix(trimmed, "file:", out rest))
        {
            return new SearchQuery(SearchField.File, rest.Trim(), value);
        }

        return new SearchQuery(SearchField.All, trimmed, value);
    }

    private static bool StartsWithPrefix(string value, string prefix, out string rest)
    {
        if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            rest = value[prefix.Length..];
            return true;
        }

        rest = string.Empty;
        return false;
    }
}
