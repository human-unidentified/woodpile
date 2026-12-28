using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Woodpile.App.Themes;

namespace Woodpile.App.Views;

public sealed class RenameBranchDialog : DialogBase
{
    public RenameBranchDialog(
        string branchName,
        IReadOnlyList<string> existingBranchNames,
        Func<string, CancellationToken, Task<bool>>? validateName = null)
        : base("Rename branch", DialogSize.Small)
    {
        Button? renameButton = null;
        var nameBox = new RefNameField(
            existingBranchNames,
            validateName,
            text: branchName,
            acceptChanged: enabled =>
            {
                if (renameButton is not null)
                {
                    renameButton.IsEnabled = enabled;
                }
            });
        var label = new TextBlock
        {
            Text = $"New name for '{branchName}':",
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            [!TextBlock.ForegroundProperty] = new DynamicResourceExtension("WpTextBrush"),
        };
        ToolTip.SetTip(label, label.Text);
        var field = new StackPanel
        {
            Classes = { "field" },
            Children = { label, nameBox },
        };
        ToolTip.SetTip(field, "Renames the branch (git branch -m <old> <new>).");
        SetBody(field);
        SetInitialFocus(nameBox, selectAll: true);
        AddCancelButton("Cancel", () => Close(null));
        renameButton = AddPrimaryButton("Rename", () =>
        {
            if (nameBox.CanAccept)
            {
                Close(nameBox.TrimmedName);
            }
        });
        renameButton.IsEnabled = false;
        nameBox.Changed += () =>
        {
            var error = nameBox.VisibleError;
            nameBox.Classes.Set("error", error is not null);
            SetFooterText(error, isError: error is not null);
        };
        Closed += (_, _) => nameBox.CancelPending();
        _ = nameBox.ValidateInitialAsync();
    }
}
