using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Themes;

public static class UiTokens
{
    public static FontFamily MonoFontFamily => Get<FontFamily>("WpMonoFontFamily");

    public static double Space(int step) => Get<double>($"Space{step}");

    public static double Size(string key) => Get<double>(key);

    public static Thickness Thickness(string key) => Get<Thickness>(key);

    private static T Get<T>(string key)
    {
        var app = Application.Current;
        if (app is not null
            && app.TryFindResource(key, app.ActualThemeVariant, out var value)
            && value is T typed)
        {
            return typed;
        }

        throw new InvalidOperationException($"UI token '{key}' is missing or has the wrong type.");
    }
}
