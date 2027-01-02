using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

public static class SidebarModeText
{
    public static SidebarMode Parse(string? value) => value switch
    {
        "Collapsed" => SidebarMode.Collapsed,
        "AutoHide" => SidebarMode.AutoHide,
        _ => SidebarMode.Pinned,
    };

    public static string ToSetting(SidebarMode mode) => mode switch
    {
        SidebarMode.Collapsed => "Collapsed",
        SidebarMode.AutoHide => "AutoHide",
        _ => Settings.SidebarSettings.DefaultMode,
    };
}
