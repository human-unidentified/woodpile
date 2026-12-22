using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

internal static class WindowFonts
{
    public static void Attach(Window window)
    {
        Apply(window);
        if (Application.Current is App app)
        {
            void Update() => Apply(window);
            app.FontSettingsChanged += Update;
            window.Closed += (_, _) => app.FontSettingsChanged -= Update;
        }
    }

    private static void Apply(Window window)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        if (app.TryFindResource("UiFontFamily", app.ActualThemeVariant, out var familyValue)
            && familyValue is FontFamily family)
        {
            window.FontFamily = family;
        }

        if (app.TryFindResource("UiFontWeight", app.ActualThemeVariant, out var weightValue)
            && weightValue is FontWeight weight)
        {
            window.FontWeight = weight;
        }

        window.FontStyle = FontStyle.Normal;
        window.FontStretch = FontStretch.Normal;
    }
}
