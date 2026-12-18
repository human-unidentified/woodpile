using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.Core.Infra;

namespace Woodpile.App.Views;

public sealed class CrashDialog : DialogBase
{
    private readonly IPlatformShell _platformShell;
    private readonly string _logPath;

    public CrashDialog(string message, string logPath, IPlatformShell platformShell)
        : base("Something went wrong")
    {
        _platformShell = platformShell;
        _logPath = logPath;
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
        AddButton("Open log", OpenLog, DialogButtonKind.Outline);
        AddPrimaryButton("Close", () => Close(), isDefault: true, isCancel: true);
    }

    private void OpenLog()
    {
        try
        {
            _platformShell.OpenFile(_logPath);
        }
        catch (Exception)
        {
            try
            {
                _platformShell.OpenFolder(Path.GetDirectoryName(_logPath) ?? ".");
            }
            catch (Exception)
            {
            }
        }
    }
}
