using Woodpile.App.Highlighting;
using Woodpile.App.Highlighting.TextMate;
using Woodpile.App.ViewModels.Syntax;

namespace Woodpile.Tests.App.Highlighting;

/// <summary>One highlighter for a test class, so each grammar loads once.</summary>
public sealed class HighlightFixture
{
    // A slow build machine must not turn a test red, so no line is ever too slow.
    public static SyntaxLimits NoTimeLimit { get; } = new()
    {
        LineTime = TimeSpan.FromHours(1),
        FileTime = TimeSpan.FromDays(100),
    };

    public List<string> Warnings { get; } = [];

    public ISyntaxHighlighter Highlighter { get; }

    public HighlightFixture() => Highlighter = new TextMateHighlighter(Warnings.Add, NoTimeLimit);

    public static SyntaxLoader CreateLoader(Action<string> warn) =>
        new(new TextMateHighlighter(warn, NoTimeLimit), new TextMateThemes(warn), new SyntaxCache());

    public HighlightedFile Highlight(string path, params string[] lines) =>
        Highlighter.Highlight(path, lines, CancellationToken.None);

    /// <summary>The scope stack at the first place of <paramref name="part"/> in the line.</summary>
    public static string ScopesAt(HighlightedFile file, IReadOnlyList<string> lines, int line, string part)
    {
        var at = lines[line].IndexOf(part, StringComparison.Ordinal);
        Assert.True(at >= 0, $"The line {line} has no '{part}'.");
        foreach (var span in file.Line(line))
        {
            if (at >= span.Start && at < span.Start + span.Length)
            {
                return string.Join(' ', file.Scopes[span.ScopeId]);
            }
        }

        return "";
    }
}
