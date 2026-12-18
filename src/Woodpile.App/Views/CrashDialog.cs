using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class CrashDialog : Window
{
    public CrashDialog(string message, string logPath)
    {
        Title = "Something went wrong";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var openLogButton = new Button { Content = "Open log" };
        var closeButton = new Button { Content = "Close", IsCancel = true, IsDefault = true };
        openLogButton.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(logPath) { UseShellExecute = true });
            }
            catch (Exception)
            {
                Process.Start(new ProcessStartInfo(Path.GetDirectoryName(logPath) ?? ".") { UseShellExecute = true });
            }
        };
        closeButton.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Something went wrong", FontSize = 16, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                },
                new TextBlock
                {
                    Text = logPath,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 11,
                    Foreground = Brushes.Gray,
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { openLogButton, closeButton },
                },
            },
        };
    }
}
