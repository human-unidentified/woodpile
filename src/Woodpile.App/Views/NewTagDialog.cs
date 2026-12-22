using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;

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
        var nameBox = new TextBox { PlaceholderText = "v1.2.0" };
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
                Close(new NewTagDialogResult(
                    nameBox.Text?.Trim() ?? string.Empty,
                    messageBox.Text?.Trim() ?? string.Empty,
                    pushBox.IsChecked == true));
            }
        });
        createButton.IsEnabled = false;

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
                validation.BeginCheck();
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
                    if (!cts.IsCancellationRequested)
                    {
                        ApplyValidation("Tag name is not valid.");
                    }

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
    }
}
