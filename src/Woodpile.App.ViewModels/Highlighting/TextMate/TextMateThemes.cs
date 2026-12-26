using TextMateSharp.Grammars;
using TextMateSharp.Themes;

namespace Woodpile.App.Highlighting.TextMate;

public sealed class TextMateThemes(Action<string> warn) : ISyntaxThemes
{
    private readonly Lazy<RegistryOptions> _options = new(() => new RegistryOptions(ThemeName.LightPlus));

    public IReadOnlyList<string> Names { get; } = Enum.GetNames<ThemeName>();

    public ISyntaxTheme? Load(string name)
    {
        if (!Names.Contains(name))
        {
            return null;
        }

        try
        {
            var options = _options.Value;
            var theme = Theme.CreateFromRawTheme(options.LoadTheme(Enum.Parse<ThemeName>(name)), options);
            return new TextMateTheme(theme);
        }
        catch (Exception exception)
        {
            warn($"Cannot load the syntax theme {name}: {exception.GetType().Name}: {exception.Message}".ReplaceLineEndings(" "));
            return null;
        }
    }
}
