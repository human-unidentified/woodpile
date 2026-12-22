using Avalonia;
using Avalonia.Controls;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;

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
        var nameBox = new TextBox { PlaceholderText = "feature/my-task" };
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
        Button? createButton = null;
        var validation = new NameValidationState(enabled =>
        {
            if (createButton is not null)
            {
                createButton.IsEnabled = enabled;
            }
        });
        createButton = AddPrimaryButton("Create", () =>
        {
            if (validation.CanAccept)
            {
                Close(new BranchDialogResult(
                    nameBox.Text?.Trim() ?? string.Empty,
                    checkoutBox.IsChecked == true,
                    useSelectedBox.IsChecked == true && selectedShortSha is not null));
            }
        });
        createButton.IsEnabled = false;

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
            if (error is null)
            {
                nameBox.Classes.Remove("error");
            }
            else
            {
                nameBox.Classes.Add("error");
            }

            SetFooterText(error, isError: error is not null);
            validation.SetResult(error is null);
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
                validation.BeginCheck();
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
                    if (!cts.IsCancellationRequested)
                    {
                        ApplyValidation("Branch name is not valid.");
                    }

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
    }
}
