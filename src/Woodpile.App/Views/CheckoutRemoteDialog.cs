using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.Views;

public sealed class CheckoutRemoteDialog : DialogBase
{
    public CheckoutRemoteDialog(
        string remoteBranchName,
        string initialLocalBranch,
        IReadOnlyList<string> existingLocalBranches,
        Func<string, CancellationToken, Task<bool>>? validateName = null)
        : base("Checkout remote branch", DialogSizing.WidthOnly(520))
    {
        var remoteBranchBox = new TextBox { Text = remoteBranchName, IsReadOnly = true };
        Button? checkoutButton = null;
        var localBranchBox = new RefNameField(
            existingLocalBranches,
            validateName,
            allowExisting: true,
            text: initialLocalBranch,
            acceptChanged: enabled =>
            {
                if (checkoutButton is not null)
                {
                    checkoutButton.IsEnabled = enabled;
                }
            })
        {
            PlaceholderText = "feature/my-task",
        };
        var existingHint = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
            Classes = { "caption", "warn" },
        };
        var trackBox = Option(
            "Track remote branch",
            null,
            true,
            "Sets the remote branch as the upstream of the new local branch (git switch --track).");
        var form = Form();
        AddRow(form, "Remote branch", remoteBranchBox);
        var localRow = Labeled(
            "Local branch name",
            localBranchBox,
            "Name of the local branch to create or switch to (git switch -c <local> --track <remote>).");
        localRow.Children.Add(existingHint);
        form.Children.Add(localRow);
        SetBody(new StackPanel
        {
            Spacing = UiTokens.Space(24),
            Children = { form, Options(trackBox) },
        });
        SetInitialFocus(localBranchBox, selectAll: true);

        void UpdateValidation()
        {
            var error = localBranchBox.VisibleError;
            localBranchBox.Classes.Set("error", error is not null);
            SetFooterText(error, isError: error is not null);
            existingHint.IsVisible = localBranchBox.IsExisting;
            existingHint.Text = localBranchBox.IsExisting
                ? $"Branch '{localBranchBox.TrimmedName}' already exists. Checkout switches to it."
                : string.Empty;
            trackBox.IsEnabled = !localBranchBox.IsExisting && localBranchBox.IsValid;
        }

        localBranchBox.Changed += UpdateValidation;
        Closed += (_, _) => localBranchBox.CancelPending();
        AddCancelButton("Cancel", () => Close(null));
        checkoutButton = AddPrimaryButton("Checkout", () =>
        {
            if (localBranchBox.CanAccept)
            {
                Close(new CheckoutRemoteDialogResult(
                    localBranchBox.TrimmedName,
                    trackBox.IsChecked == true,
                    localBranchBox.IsExisting));
            }
        });
        checkoutButton.IsEnabled = false;
        UpdateValidation();
        _ = localBranchBox.ValidateInitialAsync();
    }
}
