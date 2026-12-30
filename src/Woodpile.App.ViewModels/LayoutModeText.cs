using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

public static class LayoutModeText
{
    public static LayoutMode Parse(string? value) => value switch
    {
        "Right" => LayoutMode.Right,
        "Off" => LayoutMode.Off,
        _ => LayoutMode.Bottom,
    };

    public static string ToSetting(LayoutMode mode) => mode switch
    {
        LayoutMode.Right => "Right",
        LayoutMode.Off => "Off",
        _ => Settings.LayoutSettings.DefaultMode,
    };
}
