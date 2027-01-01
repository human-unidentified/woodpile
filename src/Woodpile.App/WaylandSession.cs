namespace Woodpile.App;

internal static class WaylandSession
{
    public static bool UseWayland(bool isLinux, string? waylandDisplay, string? sessionType)
        => isLinux
            && !string.IsNullOrEmpty(waylandDisplay)
            && !string.Equals(sessionType, "x11", StringComparison.OrdinalIgnoreCase);
}
