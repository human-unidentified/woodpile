using TextMateSharp.Grammars;
using TextMateSharp.Themes;
using Woodpile.App.Highlighting;
using Woodpile.App.Highlighting.TextMate;
using Woodpile.App.Themes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App.Highlighting;

public sealed class SyntaxThemeOptionTests
{
    public static TheoryData<bool, string> OfferedThemes()
    {
        var data = new TheoryData<bool, string>();
        foreach (var isDark in new[] { false, true })
        {
            foreach (var option in SyntaxThemeOptions.For(isDark))
            {
                data.Add(isDark, option.Name);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(OfferedThemes))]
    public void EveryColorOfAnOfferedTheme_IsReadableOnTheDiffRows(bool isDark, string name)
    {
        var palette = TokenPalette.Load(isDark ? "Dark" : "Light");
        var options = new RegistryOptions(ThemeName.LightPlus);
        var theme = Theme.CreateFromRawTheme(options.LoadTheme(Enum.Parse<ThemeName>(name)), options);
        var colors = theme.GetColorMap().Select(SyntaxColor.FromHex).OfType<SyntaxColor>().ToList();

        Assert.NotEmpty(colors);
        foreach (var keys in new[] { SyntaxContrast.BackgroundKeys, SyntaxContrast.WordBackgroundKeys })
        {
            var backgrounds = palette.Get(keys);
            foreach (var color in colors)
            {
                var readable = SyntaxContrast.Readable(color, isDark, backgrounds);
                var contrast = AccentColors.MinContrast(readable, backgrounds);
                Assert.True(contrast >= AccentColors.TextContrast, $"{name} {color} is drawn with {contrast:0.00}:1");
            }
        }
    }

    [Theory]
    [MemberData(nameof(OfferedThemes))]
    public void AnOfferedTheme_Loads_AndTheNoticesNameIt(bool isDark, string name)
    {
        Assert.NotNull(new TextMateThemes(_ => { }).Load(name));
        var notices = File.ReadAllText(Path.Combine(RepositoryRoot.Locate(), "THIRD-PARTY-NOTICES.txt"));
        var label = SyntaxThemeOptions.For(isDark).Single(option => option.Name == name).Label;
        Assert.Contains(label, notices, StringComparison.Ordinal);
    }

    [Fact]
    public void Readable_KeepsAColorThatIsReadableAlready()
    {
        var backgrounds = TokenPalette.Load("Light").Get(SyntaxContrast.BackgroundKeys);

        Assert.Equal(new Rgb(0, 0, 255), SyntaxContrast.Readable(new SyntaxColor(0, 0, 255), dark: false, backgrounds));
    }

    [Theory]
    [InlineData(null, false, "LightPlus")]
    [InlineData("Monokai", true, "DarkPlus")]
    [InlineData("DarkPlus", false, "LightPlus")]
    [InlineData("dracula", true, "Dracula")]
    public void Normalize_GivesAnOfferedTheme(string? name, bool isDark, string expected) =>
        Assert.Equal(expected, SyntaxThemeOptions.Normalize(name, isDark));
}
