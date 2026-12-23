using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Shell;

namespace Woodpile.App.Views;

/// <summary>The result is true when the user chose the restart.</summary>
public sealed class CrashDialog : DialogBase
{
    private readonly IPlatformShell _platformShell;
    private readonly string _logPath;

    public CrashDialog(CrashDialogKind kind, string message, string logPath, IPlatformShell platformShell)
        : base("Something went wrong", DialogSize.Medium)
    {
        _platformShell = platformShell;
        _logPath = logPath;

        SetBody(new StackPanel
        {
            Spacing = UiTokens.Space(12),
            Children =
            {
                new TextBlock
                {
                    Text = Advice(kind),
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "mono", "text" },
                },
                new TextBlock
                {
                    Text = logPath,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "mono", "muted" },
                },
            },
        });
        AddButton("Open log", OpenLog, DialogButtonKind.Outline);
        AddCancelButton(kind == CrashDialogKind.RestartOrContinue ? "Continue" : "Close Woodpile", () => Close(false));
        AddPrimaryButton(
            kind == CrashDialogKind.OpenWithoutTabsOrClose ? "Open without tabs" : "Restart Woodpile",
            () => Close(true));
    }

    private static string Advice(CrashDialogKind kind) => kind switch
    {
        CrashDialogKind.RestartOrContinue =>
            "You can continue, but a restart is safer. It keeps the open tabs and the message of a new commit.",
        CrashDialogKind.RestartOrClose =>
            "This is not the first error, so Woodpile cannot continue. A restart keeps the open tabs and the message of a new commit.",
        _ =>
            "An error came right after the restart. Woodpile can start without your tabs. They open again at the next normal start.",
    };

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
