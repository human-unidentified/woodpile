using Avalonia.Media;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;

namespace Woodpile.App.Views;

internal static class AvaloniaFonts
{
    public static FontWeight ToFontWeight(this TextWeight weight) => (FontWeight)(int)weight;

    public static TextWeight ToTextWeight(this FontWeight weight) => (TextWeight)(int)weight;

    public static Typeface ToTypeface(this FontSelection selection)
    {
        var family = string.IsNullOrWhiteSpace(selection.Family)
            ? Settings.UiSettings.DefaultDiffFontFamily
            : selection.Family;
        var weight = selection.Weight.ToFontWeight();
        var resolved = FontFamilyFallback.Resolve(
            family,
            Settings.UiSettings.DefaultDiffFontFamily,
            name => FontSafety.CanLoadFamilyName(name, FontStyle.Normal, weight, FontStretch.Normal));
        var fontFamily = string.IsNullOrWhiteSpace(resolved)
            ? FontFamily.Default
            : new FontFamily(resolved);
        return new Typeface(fontFamily, FontStyle.Normal, weight, FontStretch.Normal);
    }
}
