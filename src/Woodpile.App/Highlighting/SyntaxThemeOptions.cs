namespace Woodpile.App.Highlighting;

/// <summary>
/// The themes that Settings offers for each look of the app. The library has more: a theme is here only
/// when its license is clear, see THIRD-PARTY-NOTICES.txt.
/// </summary>
public static class SyntaxThemeOptions
{
    public static IReadOnlyList<SyntaxThemeOption> Light { get; } =
    [
        new("LightPlus", "Light+"),
        new("Light", "Light (Visual Studio)"),
        new("HighContrastLight", "Light High Contrast"),
        new("AtomOneLight", "One Light"),
    ];

    public static IReadOnlyList<SyntaxThemeOption> Dark { get; } =
    [
        new("DarkPlus", "Dark+"),
        new("Dark", "Dark (Visual Studio)"),
        new("HighContrastDark", "Dark High Contrast"),
        new("AtomOneDark", "One Dark"),
        new("Dracula", "Dracula"),
    ];

    public static IReadOnlyList<SyntaxThemeOption> For(bool isDark) => isDark ? Dark : Light;

    /// <returns>The offered theme of that name, or the default of the look for any other value.</returns>
    public static string Normalize(string? name, bool isDark)
    {
        var options = For(isDark);
        return options.FirstOrDefault(option => string.Equals(option.Name, name, StringComparison.OrdinalIgnoreCase))?.Name
            ?? options[0].Name;
    }
}
