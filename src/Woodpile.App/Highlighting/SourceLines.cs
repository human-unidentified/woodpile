namespace Woodpile.App.Highlighting;

public static class SourceLines
{
    /// <summary>
    /// Splits a file as git counts its lines: only LF ends a line. <see cref="File.ReadAllLines(string)"/>
    /// also breaks at a lone CR, so its line numbers can differ from the diff.
    /// It copies the text and has no limit, so the caller checks the size first.
    /// </summary>
    public static IReadOnlyList<string> Split(string text)
    {
        if (text.Length == 0)
        {
            return [];
        }

        var lines = text.Split('\n');
        var count = text[^1] == '\n' ? lines.Length - 1 : lines.Length;
        return lines.Take(count).Select(line => line.EndsWith('\r') ? line[..^1] : line).ToArray();
    }
}
