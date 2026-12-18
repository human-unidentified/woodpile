using System.Globalization;
using Avalonia.Media;

namespace Woodpile.App.ViewModels;

public sealed record FontSelection(
    string Family,
    double Size,
    FontStyle Style,
    FontWeight Weight,
    FontStretch Stretch)
{
    public FontSelection Normalize()
    {
        var family = (Family ?? string.Empty).Trim();
        var size = double.IsFinite(Size) ? Math.Clamp(Size, 8, 32) : 12;
        return new FontSelection(family, size, Style, Weight, Stretch);
    }

    public Typeface ToTypeface() => new(
        string.IsNullOrWhiteSpace(Family) ? FontFamily.Default : new FontFamily(Family),
        Style,
        Weight,
        Stretch);

    public string DisplayName
    {
        get
        {
            var family = string.IsNullOrWhiteSpace(Family) ? "System default" : Family;
            return $"{family} — {Style} / {Weight} / {Stretch}, {Size.ToString("0.#", CultureInfo.InvariantCulture)} pt";
        }
    }

    public static FontStyle ParseStyle(string? value) =>
        Enum.TryParse<FontStyle>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : FontStyle.Normal;

    public static FontWeight ParseWeight(string? value) =>
        Enum.TryParse<FontWeight>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : FontWeight.Normal;

    public static FontStretch ParseStretch(string? value) =>
        Enum.TryParse<FontStretch>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : FontStretch.Normal;
}
