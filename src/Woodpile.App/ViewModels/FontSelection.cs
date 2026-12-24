using System.Globalization;
using Avalonia.Media;
using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

public sealed record FontSelection(
    string Family,
    double Size,
    FontWeight Weight)
{
    public FontSelection Normalize()
    {
        var family = (Family ?? string.Empty).Trim();
        var size = double.IsFinite(Size) ? Math.Clamp(Size, 8, 32) : Settings.UiSettings.DefaultUiFontSize;
        return new FontSelection(family, size, Weight);
    }

    public Typeface ToTypeface()
    {
        var family = string.IsNullOrWhiteSpace(Family)
            ? FontSafety.DefaultDiffFontFamily
            : Family;
        var resolved = FontFamilyFallback.Resolve(
            family,
            FontSafety.DefaultDiffFontFamily,
            name => FontSafety.CanLoadFamilyName(name, FontStyle.Normal, Weight, FontStretch.Normal));
        var fontFamily = string.IsNullOrWhiteSpace(resolved)
            ? FontFamily.Default
            : new FontFamily(resolved);
        return new Typeface(fontFamily, FontStyle.Normal, Weight, FontStretch.Normal);
    }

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
