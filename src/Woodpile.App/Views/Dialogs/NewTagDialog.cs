using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.Views;

public sealed class NewTagDialog : DialogBase
{
    public NewTagDialog(
        string shortSha,
        string subject,
        string? pushRemote = null,
        IReadOnlyList<string>? existingTagNames = null,
        Func<string, CancellationToken, Task<bool>>? validateName = null)
        : base("New tag", new DialogSizing(520, null, 520, null, DialogResize.Both))
    {
        Button? createButton = null;
        var nameBox = new RefNameField(
            existingTagNames,
            validateName,
            emptyMessage: "Enter a tag name.",
            invalidMessage: "Tag name is not valid.",
            existingMessage: name => $"Tag \"{name}\" already exists.",
            acceptChanged: enabled =>
            {
                if (createButton is not null)
                {
                    createButton.IsEnabled = enabled;
                }
            })
        {
            PlaceholderText = "v1.2.0",
        };
        var messageBox = new TextBox
        {
            PlaceholderText = "Release 1.2.0",
            AcceptsReturn = true,
            MinHeight = 70,
            TextWrapping = TextWrapping.Wrap,
        };
        var pushBox = Option(
            string.IsNullOrWhiteSpace(pushRemote) ? "Push tag" : $"Push tag to {pushRemote}",
            null,
            false,
            "Pushes the tag to the remote after creating it (git push <remote> <tag>).");
        pushBox.IsVisible = !string.IsNullOrWhiteSpace(pushRemote);

        var targetCaption = Caption("Starts at", shortSha, $"  {subject}", mono: true);
        var nameRow = Labeled("Name", Below(nameBox, targetCaption), "Name of the new tag (git tag <name>).");

        var messageRow = LabeledFill(
            "Message (optional)",
            messageBox,
            "Optional annotated tag message. Leave empty for a lightweight tag.");
        var body = FormRows(1, nameRow, messageRow);
        if (!string.IsNullOrWhiteSpace(pushRemote))
        {
            var options = Options(pushBox);
            options.Margin = new Thickness(0, UiTokens.Space(8), 0, 0);
            body.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(options, 2);
            body.Children.Add(options);
        }

        SetBody(body);
        AddCancelButton("Cancel", () => Close(null));
        createButton = AddPrimaryButton("Create", () =>
        {
            if (nameBox.CanAccept)
            {
                Close(new NewTagDialogResult(
                    nameBox.TrimmedName,
                    messageBox.Text?.Trim() ?? string.Empty,
                    pushBox.IsChecked == true));
            }
        });
        createButton.IsEnabled = false;
        nameBox.Changed += () =>
        {
            var error = nameBox.VisibleError;
            nameBox.Classes.Set("error", error is not null);
            SetFooterText(error, isError: error is not null);
        };
        Closed += (_, _) => nameBox.CancelPending();
    }
}
