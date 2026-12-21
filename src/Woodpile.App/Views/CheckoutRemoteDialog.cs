using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class CheckoutRemoteDialog : DialogBase
{
    public CheckoutRemoteDialog(
        string remoteBranchName,
        string initialLocalBranch,
        IReadOnlyList<string> existingLocalBranches,
        Func<string, CancellationToken, Task<bool>>? validateName = null)
        : base("Checkout remote branch", DialogSize.Small)
    {
        var remoteBranchBox = new TextBox { Text = remoteBranchName, IsReadOnly = true };
        var localBranchBox = new TextBox { Text = initialLocalBranch, PlaceholderText = "Local branch name" };
        var existingHint = new TextBlock
        {
            Foreground = ResourceBrush("WpWarnBrush"),
            FontSize = ResourceDouble("UiFont12", 12),
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };
        var localRow = WithHint(new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "Local branch name" },
                localBranchBox,
            },
        }, "Name of the local branch to create or switch to (git switch -c <local> --track <remote>).");
        var trackBox = WithHint(new CheckBox
        {
            Content = "Track remote branch",
            IsChecked = true,
        }, "Sets the remote branch as the upstream of the new local branch (git switch --track).");
        SetBody(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new TextBlock { Text = "Remote branch" },
                        remoteBranchBox,
                    },
                },
                localRow,
                existingHint,
                trackBox,
            },
        });

        var existingNames = existingLocalBranches.ToHashSet(StringComparer.Ordinal);
        Button? checkoutButton = null;
        var formValid = false;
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
            formValid = error is null && name.Length > 0;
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
            if (checkoutButton is not null)
            {
                checkoutButton.IsEnabled = formValid;
            }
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
                formValid = false;
                if (checkoutButton is not null)
                {
                    checkoutButton.IsEnabled = false;
                }

                localBranchBox.Classes.Remove("error");
                SetFooterText(null);
                existingHint.IsVisible = false;
                trackBox.IsEnabled = false;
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
            if (formValid)
            {
                Close(new CheckoutRemoteDialogResult(
                    localBranchBox.Text?.Trim() ?? string.Empty,
                    trackBox.IsChecked == true,
                    IsExisting()));
            }
        });
        _ = ValidateNameAsync();
        Opened += (_, _) =>
        {
            localBranchBox.Focus();
            localBranchBox.SelectAll();
        };
    }
}
