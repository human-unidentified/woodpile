using Woodpile.App.Highlighting;
using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>The choices of the user for syntax colors. <see cref="Normalize"/> makes any value usable.</summary>
public sealed record SyntaxPreferences(bool Enabled, int MaxFileMegabytes, string LightTheme, string DarkTheme)
{
    public static SyntaxPreferences Default { get; } = From(new Settings.UiSettings());

    public int MaxFileBytes => MaxFileMegabytes * 1024 * 1024;

    public static SyntaxPreferences From(Settings.UiSettings settings) => new SyntaxPreferences(
        settings.HighlightSyntax,
        settings.SyntaxMaxFileMegabytes,
        settings.SyntaxThemeLight,
        settings.SyntaxThemeDark).Normalize();

    public SyntaxPreferences Normalize() => new(
        Enabled,
        Settings.UiSettings.ClampSyntaxMaxFileMegabytes(MaxFileMegabytes),
        SyntaxThemeOptions.Normalize(LightTheme, isDark: false),
        SyntaxThemeOptions.Normalize(DarkTheme, isDark: true));

    public void WriteTo(Settings.UiSettings settings)
    {
        settings.HighlightSyntax = Enabled;
        settings.SyntaxMaxFileMegabytes = MaxFileMegabytes;
        settings.SyntaxThemeLight = LightTheme;
        settings.SyntaxThemeDark = DarkTheme;
    }
}
