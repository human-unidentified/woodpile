using System.Globalization;
using System.Xml.Linq;
using Woodpile.App.Themes;

namespace Woodpile.Core.Tests.Fixtures;

internal sealed class TokenPalette
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private readonly Dictionary<string, Rgb> _colors;

    private TokenPalette(Dictionary<string, Rgb> colors) => _colors = colors;

    public static TokenPalette Load(string theme)
    {
        var path = Path.Combine(RepositoryRoot.Locate(), "src", "Woodpile.App", "Themes", "Tokens.axaml");
        var document = XDocument.Load(path);
        var dictionary = document.Descendants()
            .First(e => e.Name.LocalName == "ResourceDictionary" && (string?)e.Attribute(Xaml + "Key") == theme);
        var colors = new Dictionary<string, Rgb>(StringComparer.Ordinal);
        foreach (var brush in dictionary.Elements().Where(e => e.Name.LocalName == "SolidColorBrush"))
        {
            var key = (string?)brush.Attribute(Xaml + "Key");
            var color = (string?)brush.Attribute("Color");
            if (key is not null && color is { Length: 7 } && color[0] == '#')
            {
                colors[key] = new Rgb(
                    byte.Parse(color.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                    byte.Parse(color.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                    byte.Parse(color.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            }
        }

        return new TokenPalette(colors);
    }

    public Rgb this[string key] => _colors.TryGetValue(key, out var color)
        ? color
        : throw new KeyNotFoundException($"Token '{key}' is not an opaque #RRGGBB brush.");

    public List<Rgb> Get(IEnumerable<string> keys) => keys.Select(key => this[key]).ToList();
}
