using Avalonia;
using Avalonia.Controls;

namespace Woodpile.App.Views;

internal static class WindowPlacement
{
    public static bool CanReportScreenPosition(Type platformImplType)
        => platformImplType.Assembly != typeof(AvaloniaWaylandPlatformExtensions).Assembly;

    public static bool CanReportScreenPosition(Window window)
        => window.PlatformImpl is not { } platformImpl
            || CanReportScreenPosition(platformImpl.GetType());

    public static PixelPoint? PositionToSave(
        bool canReportPosition,
        PixelPoint observedPosition,
        PixelPoint? savedPosition)
        => canReportPosition ? observedPosition : savedPosition;

    // A large font needs a taller window, but never one that is taller than the screen.
    public static double MinHeight(Window window, double defaultHeight, double fontScale)
    {
        var height = Math.Round(defaultHeight * fontScale);
        if ((window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary) is { } screen)
        {
            var frame = window.FrameSize is { } size ? size.Height - window.ClientSize.Height : 0;
            height = Math.Min(height, Math.Floor((screen.WorkingArea.Height / screen.Scaling) - frame));
        }

        return Math.Max(defaultHeight, height);
    }

    // The minimum wins over a screen that is too small for it.
    public static Size FitSize(Window window, Size size, Size minimum)
    {
        var max = new Size(double.PositiveInfinity, double.PositiveInfinity);
        if ((window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary) is { } screen)
        {
            max = screen.WorkingArea.Size.ToSize(screen.Scaling);
        }

        return new Size(
            Math.Max(minimum.Width, Math.Min(size.Width, max.Width)),
            Math.Max(minimum.Height, Math.Min(size.Height, max.Height)));
    }

    // Unlike EnsureVisible, the whole window with its title bar goes into the working area.
    public static void KeepOnScreen(Window window)
    {
        if ((window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary) is not { } screen)
        {
            return;
        }

        var frame = window.FrameSize is { } outer ? outer - window.ClientSize : default;
        var area = screen.WorkingArea;
        var available = area.Size.ToSize(screen.Scaling);
        window.Width = Math.Max(window.MinWidth, Math.Min(window.Width, available.Width - frame.Width));
        window.Height = Math.Max(window.MinHeight, Math.Min(window.Height, available.Height - frame.Height));
        var pixels = PixelSize.FromSize(new Size(window.Width, window.Height) + frame, screen.Scaling);
        window.Position = new PixelPoint(
            Math.Clamp(window.Position.X, area.X, Math.Max(area.X, area.Right - pixels.Width)),
            Math.Clamp(window.Position.Y, area.Y, Math.Max(area.Y, area.Bottom - pixels.Height)));
    }

    public static PixelPoint EnsureVisible(Window window, PixelPoint position, double width, double height)
    {
        var screens = window.Screens;
        if (screens.All.Count == 0)
        {
            return position;
        }

        var scaling = screens.ScreenFromPoint(position)?.Scaling ?? screens.Primary?.Scaling ?? 1.0;
        var pixelWidth = Math.Max(1, (int)Math.Round(width * scaling));
        var pixelHeight = Math.Max(1, (int)Math.Round(height * scaling));
        var windowRight = position.X + pixelWidth;
        var windowBottom = position.Y + pixelHeight;
        foreach (var screen in screens.All)
        {
            var area = screen.WorkingArea;
            var left = Math.Max(area.X, position.X);
            var top = Math.Max(area.Y, position.Y);
            var right = Math.Min(area.X + area.Width, windowRight);
            var bottom = Math.Min(area.Y + area.Height, windowBottom);
            if (right - left >= 120 && bottom - top >= 80)
            {
                return position;
            }
        }

        var primary = screens.Primary ?? screens.All[0];
        var primaryArea = primary.WorkingArea;
        var primaryWidth = (int)Math.Round(width * primary.Scaling);
        var primaryHeight = (int)Math.Round(height * primary.Scaling);
        var centerX = primaryArea.X + Math.Max(0, (primaryArea.Width - primaryWidth) / 2);
        var centerY = primaryArea.Y + Math.Max(0, (primaryArea.Height - primaryHeight) / 2);
        return new PixelPoint(centerX, centerY);
    }

}
