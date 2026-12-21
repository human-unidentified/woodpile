using System.Globalization;
using Woodpile.App.Themes;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.App;

public sealed class AccentContrastTests
{
    // 0078D4 is the Windows default accent. 4CC2FF is a light system accent.
    private static readonly string[] ExtraAccents = ["#0078D4", "#4CC2FF", "#FFB900", "#E81123", "#000000", "#FFFFFF"];

    public static TheoryData<string, string> ThemesAndAccents()
    {
        var data = new TheoryData<string, string>();
        foreach (var theme in new[] { "Light", "Dark" })
        {
            foreach (var accent in AccentPresets.Values.Concat(ExtraAccents))
            {
                data.Add(theme, accent);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ThemesAndAccents))]
    internal void AccentText_Fill_AndForeground_MeetContrast(string theme, string hex)
    {
        var palette = TokenPalette.Load(theme);
        var dark = theme == "Dark";
        var accent = Parse(hex);

        var text = AccentColors.TextColor(accent, dark, palette.Get(AccentColors.TextBackgroundKeys));
        var fill = AccentColors.FillColor(accent, dark, palette.Get(AccentColors.FillBackgroundKeys));
        var foreground = AccentColors.ForegroundOn(fill);

        Assert.True(
            AccentColors.MinContrast(text, palette.Get(AccentColors.TextBackgroundKeys)) >= AccentColors.TextContrast,
            $"{theme} {hex}: accent text is below {AccentColors.TextContrast}:1");
        Assert.True(
            AccentColors.MinContrast(fill, palette.Get(AccentColors.FillBackgroundKeys)) >= AccentColors.FillContrast,
            $"{theme} {hex}: accent fill is below {AccentColors.FillContrast}:1");
        Assert.True(
            AccentColors.Contrast(foreground, fill) >= AccentColors.TextContrast,
            $"{theme} {hex}: text on the accent fill is below {AccentColors.TextContrast}:1");
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void StatusTextTokens_MeetContrastOnEverySurface(string theme)
    {
        var palette = TokenPalette.Load(theme);
        string[] surfaces =
        [
            "WpBgBrush", "WpPaneBrush", "WpCardBrush", "WpHoverBrush", "WpSelBrush",
            "WpAddBgBrush", "WpDelBgBrush", "WpHunkBrush", "WpWarnBgBrush", "WpWtBgBrush",
        ];
        string[] texts = ["WpTextBrush", "WpMutedBrush", "WpOkBrush", "WpWarnBrush", "WpDangerBrush"];
        var failures = new List<string>();
        foreach (var text in texts)
        {
            foreach (var surface in surfaces)
            {
                var ratio = AccentColors.Contrast(palette[text], palette[surface]);
                if (ratio < AccentColors.TextContrast)
                {
                    failures.Add($"{theme}: {text} on {surface} is {ratio:0.00}:1");
                }
            }
        }

        AddIfLow(failures, theme, palette, "WpSelTextBrush", "WpSelBrush", AccentColors.TextContrast);
        AddIfLow(failures, theme, palette, "WpDangerForegroundBrush", "WpDangerBrush", AccentColors.TextContrast);
        for (var lane = 0; lane < 6; lane++)
        {
            AddIfLow(failures, theme, palette, $"WpLane{lane}Brush", "WpCardBrush", AccentColors.FillContrast);
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static void AddIfLow(List<string> failures, string theme, TokenPalette palette, string first, string second, double minimum)
    {
        var ratio = AccentColors.Contrast(palette[first], palette[second]);
        if (ratio < minimum)
        {
            failures.Add($"{theme}: {first} on {second} is {ratio:0.00}:1, minimum {minimum}:1");
        }
    }

    private static Rgb Parse(string hex) => new(
        byte.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        byte.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        byte.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
}
