using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.Core.Git;

namespace Woodpile.App.Views;

public sealed class GitTooOldDialog : DialogBase
{
    public GitTooOldDialog(string version, string executablePath)
        : base("Git is too old")
    {
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        SetBody(new TextBlock
        {
            Text = GitVersionRequirement.TooOldMessage(version, executablePath),
            TextWrapping = TextWrapping.Wrap,
        });

        var exitButton = AddButton(
            "Exit",
            () => Close(false),
            DialogButtonKind.Primary,
            isDefault: true,
            isCancel: true);
        AddButton(
            "Choose Git…",
            () => Close(true),
            DialogButtonKind.Outline);
        Opened += (_, _) => exitButton.Focus();
    }
}
