using Avalonia;
using Avalonia.Controls;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.Views;

public sealed class BranchDialog : DialogBase
{
    public BranchDialog(
        string? selectedShortSha,
        string? selectedSubject = null,
        string? startBranch = null,
        string? startLabelText = null,
        IReadOnlyList<string>? existingBranchNames = null,
        Func<string, CancellationToken, Task<bool>>? validateName = null)
        : base("Create branch", DialogSize.Medium)
    {
        Button? createButton = null;
        var nameBox = new RefNameField(
            existingBranchNames,
            validateName,
            acceptChanged: enabled =>
            {
                if (createButton is not null)
                {
                    createButton.IsEnabled = enabled;
                }
            })
        {
            PlaceholderText = "feature/my-task",
        };
        var checkoutBox = Option(
            "Check out after creating",
            null,
            true,
            "Switches the working copy to the new branch.");
        var useSelectedBox = Option(
            "Start at the selected commit",
            selectedSubject,
            false,
            "Creates the branch at the selected commit instead of the current branch.",
            selectedShortSha);
        useSelectedBox.IsVisible = selectedShortSha is not null;

        Control nameField = nameBox;
        if (startBranch is not null)
        {
            nameField = Below(nameBox, Caption("Starts from", startLabelText ?? startBranch));
        }

        var nameRow = Labeled(
            "Branch name",
            nameField,
            "Name of the new branch (git branch <name> or git switch -c <name>).");

        var form = Form();
        form.Children.Add(nameRow);
        var options = Options(checkoutBox);
        if (selectedShortSha is not null)
        {
            options.Children.Add(useSelectedBox);
        }

        SetBody(new StackPanel
        {
            Spacing = UiTokens.Space(24),
            Children = { form, options },
        });
        AddCancelButton("Cancel", () => Close(null));
        createButton = AddPrimaryButton("Create", () =>
        {
            if (nameBox.CanAccept)
            {
                Close(new BranchDialogResult(
                    nameBox.TrimmedName,
                    checkoutBox.IsChecked == true,
                    useSelectedBox.IsChecked == true && selectedShortSha is not null));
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
