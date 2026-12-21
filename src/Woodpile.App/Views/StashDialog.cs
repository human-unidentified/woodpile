using Avalonia;
using Avalonia.Controls;

namespace Woodpile.App.Views;

public sealed class StashDialog : DialogBase
{
    public StashDialog()
        : base("Stash changes", DialogSize.Small)
    {
        var messageBox = new TextBox { PlaceholderText = "Message (optional)" };
        var untrackedBox = new CheckBox { Content = "Include untracked files", IsChecked = false };
        var form = Form();
        AddRow(form, "Message", messageBox);
        AddRow(form, string.Empty, untrackedBox);
        SetBody(form);
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Stash", () => Close(new StashDialogResult(
            messageBox.Text?.Trim() ?? string.Empty,
            untrackedBox.IsChecked == true)));
    }
}
