using Woodpile.App.Highlighting;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>The syntax colors of one file in Contents, with its themes for the current look.</summary>
public sealed class FileSyntax(SyntaxSideColors colors, ISyntaxTheme? light, ISyntaxTheme? dark)
{
    public SyntaxSideColors Colors { get; } = colors;

    public ISyntaxTheme? Theme(bool isDark) => isDark ? dark : light;

    public SyntaxColor?[] Palette(bool isDark) => Colors.Palette(Theme(isDark));

    public ReadOnlySpan<SyntaxSpan> SpansFor(int number, string originalLine) =>
        Colors.SpansFor(number, originalLine);
}
