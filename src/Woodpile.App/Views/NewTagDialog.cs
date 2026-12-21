using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class NewTagDialog : DialogBase
{
    public NewTagDialog(
        string shortSha,
        string subject,
        string? pushRemote = null,
        IReadOnlyList<string>? existingTagNames = null,
        Func<string, CancellationToken, Task<bool>>? validateName = null)
        : base("New tag", DialogSize.Medium)
    {
        var nameBox = new TextBox { PlaceholderText = "Tag name" };
        var messageBox = new TextBox
        {
            PlaceholderText = "Annotated tag message (optional)",
            AcceptsReturn = true,
            Height = 70,
            TextWrapping = TextWrapping.Wrap,
        };
        var pushBox = WithHint(new CheckBox
        {
            Content = string.IsNullOrWhiteSpace(pushRemote) ? "Push tag" : $"Push tag to {pushRemote}",
            IsChecked = false,
            IsVisible = !string.IsNullOrWhiteSpace(pushRemote),
        }, "Pushes the tag to the remote after creating it (git push <remote> <tag>).");

        var form = Form();
        AddRow(form, "Name", nameBox, "Name of the new tag (git tag <name>).");
        AddRow(form, "Target", new TextBlock
        {
            Text = $"{shortSha}  {subject}",
            Foreground = ResourceBrush("WpMutedBrush"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        });
        AddRow(
            form,
            "Message (optional)",
            messageBox,
            "Optional annotated tag message. Leave empty for a lightweight tag.");
        if (!string.IsNullOrWhiteSpace(pushRemote))
        {
            AddRow(form, string.Empty, pushBox);
        }

        SetBody(form);
        AddCancelButton("Cancel", () => Close(null));
        var formValid = false;
        var createButton = AddPrimaryButton("Create", () =>
        {
            if (formValid)
            {
                Close(new NewTagDialogResult(
                    nameBox.Text?.Trim() ?? string.Empty,
                    messageBox.Text?.Trim() ?? string.Empty,
                    pushBox.IsChecked == true));
            }
        });

        var existingNames = (existingTagNames ?? []).ToHashSet(StringComparer.Ordinal);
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
                ApplyValidation("Enter a tag name.");
                return;
            }

            if (existingNames.Contains(name))
            {
                ApplyValidation($"Tag \"{name}\" already exists.");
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

                    ApplyValidation(valid ? null : "Tag name is not valid.");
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
                        ApplyValidation("Tag name is not valid.");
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
