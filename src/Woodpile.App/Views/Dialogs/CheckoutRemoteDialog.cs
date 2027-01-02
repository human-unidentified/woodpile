using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.Views;

public sealed class CheckoutRemoteDialog : DialogBase
{
    public CheckoutRemoteDialog(
        string remoteBranchName,
        string initialLocalBranch,
        IReadOnlyList<string> existingLocalBranches,
        Func<string, CancellationToken, Task<bool>>? validateName = null,
        IReadOnlyDictionary<string, BranchWorktree>? worktrees = null)
        : base("Checkout remote branch", DialogSizing.WidthOnly(520))
    {
        var remoteBranchBox = new TextBox { Text = remoteBranchName, IsReadOnly = true };
        Button? checkoutButton = null;
        BranchWorktree? worktree = null;
        var localBranchBox = new RefNameField(
            existingLocalBranches,
            validateName,
            allowExisting: true,
            text: initialLocalBranch,
            acceptChanged: enabled =>
            {
                if (checkoutButton is not null)
                {
                    checkoutButton.IsEnabled = enabled && worktree?.IsMissing != true;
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
            worktree = localBranchBox.IsExisting ? worktrees?.GetValueOrDefault(localBranchBox.TrimmedName) : null;
            existingHint.Text = !localBranchBox.IsExisting ? string.Empty
                : DisabledActionRules.CheckoutBlockedReason(isCurrentBranch: false, worktree)
                    ?? $"Branch '{localBranchBox.TrimmedName}' already exists. Checkout switches to it.";
            if (checkoutButton is not null)
            {
                checkoutButton.Content = worktree is { IsMissing: false } ? "Open worktree" : "Checkout";
                checkoutButton.IsEnabled = localBranchBox.CanAccept && worktree?.IsMissing != true;
            }
            trackBox.IsEnabled = !localBranchBox.IsExisting && localBranchBox.IsValid;
        }

        localBranchBox.Changed += UpdateValidation;
        Closed += (_, _) => localBranchBox.CancelPending();
        AddCancelButton("Cancel", () => Close(null));
        checkoutButton = AddPrimaryButton("Checkout", () =>
        {
            if (localBranchBox.CanAccept && worktree?.IsMissing != true)
            {
                Close(new CheckoutRemoteDialogResult(
                    localBranchBox.TrimmedName,
                    trackBox.IsChecked == true,
                    localBranchBox.IsExisting));
            }
        });
        UpdateValidation();
        _ = localBranchBox.ValidateInitialAsync();
    }
}
