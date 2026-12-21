using Avalonia;
using Avalonia.Controls;

namespace Woodpile.App.Views;

public sealed class BranchDialog : DialogBase
{
    public BranchDialog(
        string? selectedShortSha,
        string? startBranch = null,
        string? startLabelText = null,
        IReadOnlyList<string>? existingBranchNames = null,
        Func<string, CancellationToken, Task<bool>>? validateName = null)
        : base("Create branch", DialogSize.Medium)
    {
        var nameBox = new TextBox { PlaceholderText = "New branch name" };
        var checkoutBox = WithHint(new CheckBox
        {
            Content = "Checkout after creating",
            IsChecked = true,
        }, "Switches the working copy to the new branch.");
        var useSelectedBox = WithHint(new CheckBox
        {
            Content = $"Create at selected commit ({selectedShortSha})",
            IsVisible = selectedShortSha is not null,
            IsChecked = false,
        }, "Creates the branch at the selected commit instead of the current branch.");

        var form = Form();
        AddRow(
            form,
            "Branch name",
            nameBox,
            "Name of the new branch (git branch <name> or git switch -c <name>).");
        if (startBranch is not null)
        {
            var startText = new TextBlock
            {
                Text = startLabelText ?? startBranch,
                FontFamily = Mono,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };
            AddRow(form, "Start from", startText);
        }

        AddRow(form, string.Empty, checkoutBox);
        if (selectedShortSha is not null)
        {
            AddRow(form, string.Empty, useSelectedBox);
        }

        SetBody(form);
        AddCancelButton("Cancel", () => Close(null));
        var formValid = false;
        var createButton = AddPrimaryButton("Create", () =>
        {
            if (formValid)
            {
                Close(new BranchDialogResult(
                    nameBox.Text?.Trim() ?? string.Empty,
                    checkoutBox.IsChecked == true,
                    useSelectedBox.IsChecked == true && selectedShortSha is not null));
            }
        });

        var existingNames = (existingBranchNames ?? []).ToHashSet(StringComparer.Ordinal);
        CancellationTokenSource? pending = null;

        void CancelPending()
        {
            pending?.Cancel();
            pending?.Dispose();
            pending = null;
        }

        void ApplyValidation(string? error)
        {
            formValid = error is null;
            if (error is null)
            {
                nameBox.Classes.Remove("error");
            }
            else
            {
                nameBox.Classes.Add("error");
            }

            SetFooterText(error, isError: error is not null);
            createButton.IsEnabled = formValid;
        }

        async Task ValidateNameAsync()
        {
            CancelPending();
            var name = nameBox.Text?.Trim() ?? string.Empty;
            if (name.Length == 0)
            {
                ApplyValidation("Enter a branch name.");
                return;
            }

            if (existingNames.Contains(name))
            {
                ApplyValidation($"Branch \"{name}\" already exists.");
                return;
            }

            if (validateName is not null)
            {
                var cts = new CancellationTokenSource();
                pending = cts;
                formValid = false;
                createButton.IsEnabled = false;
                nameBox.Classes.Remove("error");
                SetFooterText(null);
                try
                {
                    var valid = await validateName(name, cts.Token);
                    if (cts.IsCancellationRequested || !string.Equals(name, nameBox.Text?.Trim(), StringComparison.Ordinal))
                    {
                        return;
                    }

                    ApplyValidation(valid ? null : "Branch name is not valid.");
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
                        ApplyValidation("Branch name is not valid.");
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

            ApplyValidation(null);
        }

        nameBox.TextChanged += (_, _) => _ = ValidateNameAsync();
        Closed += (_, _) => CancelPending();
        _ = ValidateNameAsync();
    }
}
