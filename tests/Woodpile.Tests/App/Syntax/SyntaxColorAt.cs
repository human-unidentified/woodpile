using Woodpile.App.Highlighting;
using Woodpile.App.Highlighting.TextMate;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App.Syntax;

internal static class SyntaxColorAt
{
    // The colors of the built-in light theme.
    public static SyntaxColor Comment { get; } = SyntaxColor.FromHex("#008000")!.Value;

    public static SyntaxColor Keyword { get; } = SyntaxColor.FromHex("#0000FF")!.Value;

    private static ISyntaxTheme LightTheme { get; } = new TextMateThemes(_ => { }).Load("LightPlus")!;

    /// <summary>The light color of the first character of <paramref name="part"/> in a diff row, or null.</summary>
    public static SyntaxColor? Light(SyntaxSideColors? side, DiffLine row, int? number, string part)
    {
        Assert.NotNull(side);
        var at = row.Text.IndexOf(part, StringComparison.Ordinal);
        Assert.True(at >= 0, $"The row '{row.Text}' has no '{part}'.");
        foreach (var span in side.SpansFor(number!.Value, row.Text))
        {
            if (at >= span.Start && at < span.Start + span.Length)
            {
                return side.Palette(LightTheme)[span.ScopeId];
            }
        }

        return null;
    }
}
