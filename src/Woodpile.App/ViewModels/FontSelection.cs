using System.Globalization;
using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

public sealed record FontSelection(
    string Family,
    double Size,
    TextWeight Weight)
{
    public FontSelection Normalize()
    {
        var family = (Family ?? string.Empty).Trim();
        var size = double.IsFinite(Size) ? Math.Clamp(Size, 8, 32) : Settings.UiSettings.DefaultUiFontSize;
        return new FontSelection(family, size, Weight);
    }

    public string DisplayName
    {
        get
        {
            var family = string.IsNullOrWhiteSpace(Family) ? "System default" : Family;
            return $"{family} — {Weight}, {Size.ToString("0.#", CultureInfo.InvariantCulture)} pt";
        }
    }

    public static TextWeight ParseWeight(string? value) =>
        Enum.TryParse<TextWeight>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : TextWeight.Normal;
}
