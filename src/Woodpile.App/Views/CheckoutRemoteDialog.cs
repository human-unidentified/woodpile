using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;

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
        var localBranchBox = new TextBox { Text = initialLocalBranch, PlaceholderText = "feature/my-task" };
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

        var existingNames = existingLocalBranches.ToHashSet(StringComparer.Ordinal);
        Button? checkoutButton = null;
        var validation = new NameValidationState(enabled =>
        {
            if (checkoutButton is not null)
            {
                checkoutButton.IsEnabled = enabled;
            }
        });
        CancellationTokenSource? pending = null;

        void CancelPending()
        {
            pending?.Cancel();
            pending?.Dispose();
            pending = null;
        }

        bool IsExisting() => existingNames.Contains(localBranchBox.Text?.Trim() ?? string.Empty);

        void ApplyValidation(string? error, string name, bool exists)
        {
            var formValid = error is null && name.Length > 0;
            if (error is null)
            {
                localBranchBox.Classes.Remove("error");
            }
            else
            {
                localBranchBox.Classes.Add("error");
            }

            SetFooterText(error, isError: error is not null);
            existingHint.IsVisible = exists;
            existingHint.Text = exists ? $"Branch '{name}' already exists. Checkout switches to it." : string.Empty;
            trackBox.IsEnabled = !exists && formValid;
            validation.SetResult(formValid);
        }

        async Task ValidateNameAsync()
        {
            CancelPending();
            var name = localBranchBox.Text?.Trim() ?? string.Empty;
            if (name.Length == 0)
            {
                ApplyValidation("Enter a branch name.", name, exists: false);
                return;
            }

            if (existingNames.Contains(name))
            {
                ApplyValidation(null, name, exists: true);
                return;
            }

            if (validateName is not null)
            {
                var cts = new CancellationTokenSource();
                pending = cts;
                validation.BeginCheck();
                existingHint.IsVisible = false;
                try
                {
                    var valid = await validateName(name, cts.Token);
                    if (cts.IsCancellationRequested || !string.Equals(name, localBranchBox.Text?.Trim(), StringComparison.Ordinal))
                    {
                        return;
                    }

                    ApplyValidation(valid ? null : "Branch name is not valid.", name, exists: false);
                    return;
                }
                catch (OperationCanceledException)
                {
                    if (!cts.IsCancellationRequested)
                    {
                        ApplyValidation("Branch name is not valid.", name, exists: false);
                    }

                    return;
                }
                catch (Exception)
                {
                    if (!cts.IsCancellationRequested)
                    {
                        ApplyValidation("Branch name is not valid.", name, exists: false);
                    }

                    return;
                }
                finally
                {
                    if (ReferenceEquals(pending, cts))
                    {
                        pending = null;
                        cts.Dispose();
                    }
                }
            }

            ApplyValidation(null, name, exists: false);
        }

        localBranchBox.TextChanged += (_, _) => _ = ValidateNameAsync();
        Closed += (_, _) => CancelPending();
        AddCancelButton("Cancel", () => Close(null));
        checkoutButton = AddPrimaryButton("Checkout", () =>
        {
            if (validation.CanAccept)
            {
                Close(new CheckoutRemoteDialogResult(
                    localBranchBox.Text?.Trim() ?? string.Empty,
                    trackBox.IsChecked == true,
                    IsExisting()));
            }
        });
        checkoutButton.IsEnabled = false;
        _ = ValidateNameAsync();
    }
}
