using Avalonia.Media;

namespace Woodpile.App.ViewModels;

internal static class FontSafety
{
    public const string DefaultDiffFontFamily = "Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono";

    public static readonly FontFamily DefaultDiffFamily = new(DefaultDiffFontFamily);

    public static bool CanLoadFamilyName(
        string family,
        FontStyle style = FontStyle.Normal,
        FontWeight weight = FontWeight.Normal,
        FontStretch stretch = FontStretch.Normal)
    {
        if (string.IsNullOrWhiteSpace(family))
        {
            return false;
        }

        try
        {
            return FontManager.Current.SystemFonts.TryGetGlyphTypeface(family, style, weight, stretch, out _);
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or ArgumentException
            or NotSupportedException
            or PlatformNotSupportedException)
        {
            return false;
        }
    }

    public static bool CanLoad(Typeface typeface)
    {
        try
        {
            return FontManager.Current.TryGetGlyphTypeface(typeface, out _);
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or ArgumentException
            or NotSupportedException
            or PlatformNotSupportedException)
        {
            return false;
        }
    }

    public static FontSelection ResolveDiffSelection(FontSelection selection)
    {
        var normalized = selection.Normalize();
        var family = FontFamilyFallback.Resolve(
            normalized.Family,
            DefaultDiffFontFamily,
            name => CanLoadFamilyName(name, FontStyle.Normal, normalized.Weight, FontStretch.Normal));
        return normalized with { Family = family };
    }

    public static Typeface EnsureTypeface(Typeface? typeface, FontFamily fallback)
    {
        if (typeface is { } requested && CanLoad(requested))
        {
            return requested;
        }

        return new Typeface(
            fallback,
            typeface?.Style ?? FontStyle.Normal,
            typeface?.Weight ?? FontWeight.Normal,
            typeface?.Stretch ?? FontStretch.Normal);
    }
}
