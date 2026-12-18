using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class CrashDialog : DialogBase
{
    public CrashDialog(string message, string logPath)
        : base("Something went wrong")
    {
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        SetBody(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = ResourceDouble("UiFont12", 12),
                },
                new TextBlock
                {
                    Text = logPath,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = ResourceDouble("UiFont11", 11),
                    Foreground = ResourceBrush("WpMutedBrush"),
                },
            },
        });
        AddButton("Open log", () =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(logPath) { UseShellExecute = true });
            }
            catch (Exception)
            {
                Process.Start(new ProcessStartInfo(Path.GetDirectoryName(logPath) ?? ".") { UseShellExecute = true });
            }
        }, DialogButtonKind.Outline);
        AddPrimaryButton("Close", () => Close(), isDefault: true, isCancel: true);
    }
}
