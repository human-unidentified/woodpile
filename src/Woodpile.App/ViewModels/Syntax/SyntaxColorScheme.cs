using Woodpile.App.Highlighting;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>The syntax theme for each look of the app. It is safe on any thread.</summary>
public sealed class SyntaxColorScheme(ISyntaxThemes themes)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, ISyntaxTheme?> _loaded = new(StringComparer.Ordinal);
    private string _light = SyntaxThemeOptions.Normalize(null, isDark: false);
    private string _dark = SyntaxThemeOptions.Normalize(null, isDark: true);

    /// <returns>False when both themes are the same as before.</returns>
    public bool Use(string light, string dark)
    {
        light = SyntaxThemeOptions.Normalize(light, isDark: false);
        dark = SyntaxThemeOptions.Normalize(dark, isDark: true);
        lock (_gate)
        {
            if (light == _light && dark == _dark)
            {
                return false;
            }

            (_light, _dark) = (light, dark);
            return true;
        }
    }

    /// <summary>The first use of a theme loads it. Null when it does not load: use the normal text color.</summary>
    public ISyntaxTheme? Theme(bool isDark)
    {
        lock (_gate)
        {
            var name = isDark ? _dark : _light;
            if (!_loaded.TryGetValue(name, out var theme))
            {
                theme = themes.Load(name);
                _loaded.Add(name, theme);
            }

            return theme;
        }
    }
}
