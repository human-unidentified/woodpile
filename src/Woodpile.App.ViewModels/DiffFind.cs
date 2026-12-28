using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public static class DiffFind
{
    public static IReadOnlyList<(int Line, int Start, int Length)> FindMatches(
        IReadOnlyList<DiffLine> lines, string text, bool matchCase)
    {
        var matches = new List<(int Line, int Start, int Length)>();
        if (text.Length == 0)
        {
            return matches;
        }

        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        for (var line = 0; line < lines.Count; line++)
        {
            var content = lines[line].Text;
            var start = 0;
            while (start <= content.Length - text.Length)
            {
                var index = content.IndexOf(text, start, comparison);
                if (index < 0)
                {
                    break;
                }

                matches.Add((line, index, text.Length));
                start = index + text.Length;
            }
        }

        return matches;
    }
}
