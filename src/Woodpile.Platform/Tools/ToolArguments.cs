using System.Text;

namespace Woodpile.Platform.Tools;

public static class ToolArguments
{
    public const string Local = "$LOCAL";
    public const string Remote = "$REMOTE";
    public const string Base = "$BASE";
    public const string Merged = "$MERGED";

    private static readonly string[] Placeholders = [Local, Remote, Base, Merged];

    /// <summary>
    /// Splits the template at spaces. A double quote groups words. Then replaces the placeholders in each word,
    /// so a path with spaces stays one argument. A backslash is not an escape character, because Windows paths use it.
    /// </summary>
    public static IReadOnlyList<string> Expand(string? template, IReadOnlyDictionary<string, string> values)
    {
        var result = new List<string>();
        foreach (var word in Split(template))
        {
            result.Add(Replace(word, values));
        }

        return result;
    }

    public static bool UsesPlaceholder(string? template, string placeholder) =>
        template?.Contains(placeholder, StringComparison.Ordinal) == true;

    private static List<string> Split(string? template)
    {
        var words = new List<string>();
        if (string.IsNullOrWhiteSpace(template))
        {
            return words;
        }

        var current = new StringBuilder();
        var hasWord = false;
        var inQuotes = false;
        foreach (var ch in template)
        {
            if (ch == '"')
            {
                inQuotes = !inQuotes;
                hasWord = true;
            }
            else if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (hasWord)
                {
                    words.Add(current.ToString());
                    current.Clear();
                    hasWord = false;
                }
            }
            else
            {
                current.Append(ch);
                hasWord = true;
            }
        }

        if (hasWord)
        {
            words.Add(current.ToString());
        }

        return words;
    }

    private static string Replace(string word, IReadOnlyDictionary<string, string> values)
    {
        var builder = new StringBuilder(word.Length);
        var index = 0;
        while (index < word.Length)
        {
            string? matched = null;
            if (word[index] == '$')
            {
                foreach (var placeholder in Placeholders)
                {
                    if (string.CompareOrdinal(word, index, placeholder, 0, placeholder.Length) == 0)
                    {
                        matched = placeholder;
                        break;
                    }
                }
            }

            if (matched is not null && values.TryGetValue(matched, out var value))
            {
                builder.Append(value);
                index += matched.Length;
            }
            else
            {
                builder.Append(word[index]);
                index++;
            }
        }

        return builder.ToString();
    }
}
