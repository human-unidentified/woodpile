using Avalonia.Media;

namespace Woodpile.App.Views;

internal static class ColorText
{
    /// <summary>Gives a color in the #RRGGBB form, or null when the text is not a color.</summary>
    public static string? ToHex(string value) =>
        Color.TryParse(value, out var color) ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : null;
}
