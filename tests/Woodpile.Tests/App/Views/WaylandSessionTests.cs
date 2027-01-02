using Woodpile.App;

namespace Woodpile.Tests.App;

public sealed class WaylandSessionTests
{
    [Theory]
    [InlineData("wayland-0", "wayland")]
    [InlineData("wayland-0", null)]
    [InlineData("wayland-0", "")]
    [InlineData("wayland-0", "tty")]
    public void UseWayland_OnLinuxWithDisplayAndWithoutX11Session_TriesWayland(string display, string? sessionType)
    {
        Assert.True(WaylandSession.UseWayland(true, display, sessionType));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void UseWayland_WithoutWaylandDisplay_DoesNotTryWayland(string? display)
    {
        Assert.False(WaylandSession.UseWayland(true, display, "wayland"));
    }

    [Theory]
    [InlineData("x11")]
    [InlineData("X11")]
    public void UseWayland_InX11Session_DoesNotTryWayland(string sessionType)
    {
        Assert.False(WaylandSession.UseWayland(true, "wayland-0", sessionType));
    }

    [Fact]
    public void UseWayland_OnNonLinux_DoesNotTryWayland()
    {
        Assert.False(WaylandSession.UseWayland(false, "wayland-0", "wayland"));
    }
}
