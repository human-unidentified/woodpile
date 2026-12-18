using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class PullConflictDialog : DialogBase
{
    public PullConflictDialog(string message)
        : base("Pull")
    {
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        SetBody(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        AddCancelButton("Cancel", () => Close(null));
        AddButton("Rebase", () => Close("Rebase"), DialogButtonKind.Outline);
        AddPrimaryButton("Merge", () => Close("Merge"));
    }
}
