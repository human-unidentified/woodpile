using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DialogThemeWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task AnOpenDialog_TakesTheColorsOfTheNewTheme() => await app.RunAsync(async driver =>
    {
        WindowDriver.Click(driver.Window.GetVisualDescendants().OfType<ToolbarButton>().Single(button => button.Label == "Settings"));
        var dialog = await driver.WaitForDialogAsync<SettingsDialog>();

        AssertColorsOf(dialog, ThemeVariant.Dark);
        AssertColorsOf(dialog, ThemeVariant.Light);

        dialog.Close();
    });

    private static void AssertColorsOf(Window dialog, ThemeVariant theme)
    {
        Application.Current!.RequestedThemeVariant = theme;
        var pane = ColorOf("WpPaneBrush", theme);
        Assert.Equal(pane, ColorOf(Pane(dialog, "lineRight").Background));
        Assert.Equal(pane, ColorOf(Pane(dialog, "lineTop").Background));
        Assert.Equal(ColorOf("WpCardBrush", theme), ColorOf(dialog.Background));
    }

    private static Border Pane(Window dialog, string line) =>
        dialog.GetVisualDescendants().OfType<Border>().First(border => border.Classes.Contains(line));

    private static Color ColorOf(string key, ThemeVariant theme) =>
        Application.Current!.TryFindResource(key, theme, out var value)
            ? ColorOf(value as IBrush)
            : throw new InvalidOperationException($"No brush '{key}'.");

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
}
