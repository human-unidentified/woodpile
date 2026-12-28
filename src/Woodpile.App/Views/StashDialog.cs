using Avalonia;
using Avalonia.Controls;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.Views;

public sealed class StashDialog : DialogBase
{
    public StashDialog()
        : base("Stash changes", DialogSize.Small)
    {
        var messageBox = new TextBox { PlaceholderText = "Half-done login form" };
        var untrackedBox = Option(
            "Include untracked files",
            null,
            false,
            "Also stashes new files that git does not track yet (git stash -u).");
        var form = Form();
        AddRow(form, "Message", messageBox, "Optional message stored with the stash (git stash push -m <message>).");
        SetBody(new StackPanel
        {
            Spacing = UiTokens.Space(24),
            Children = { form, Options(untrackedBox) },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Stash", () => Close(new StashDialogResult(
            messageBox.Text?.Trim() ?? string.Empty,
            untrackedBox.IsChecked == true)));
    }
}
