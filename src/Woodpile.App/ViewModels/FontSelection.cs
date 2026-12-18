using System.Globalization;
using Avalonia.Media;

namespace Woodpile.App.ViewModels;

public sealed record FontSelection(
    string Family,
    double Size,
    FontWeight Weight)
{
    public FontSelection Normalize()
    {
        var family = (Family ?? string.Empty).Trim();
        var size = double.IsFinite(Size) ? Math.Clamp(Size, 8, 32) : 12;
        return new FontSelection(family, size, Weight);
    }

    public Typeface ToTypeface() => new(
        string.IsNullOrWhiteSpace(Family) ? FontFamily.Default : new FontFamily(Family),
        FontStyle.Normal,
        Weight,
        FontStretch.Normal);

    public string DisplayName
    {
        get
        {
            var family = string.IsNullOrWhiteSpace(Family) ? "System default" : Family;
            return $"{family} — {Weight}, {Size.ToString("0.#", CultureInfo.InvariantCulture)} pt";
        }
    }

    public static FontWeight ParseWeight(string? value) =>
        Enum.TryParse<FontWeight>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : FontWeight.Normal;
}
