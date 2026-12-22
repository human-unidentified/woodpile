using Avalonia;
using Avalonia.Controls;

namespace Woodpile.App.Views;

internal static class WindowPlacement
{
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
