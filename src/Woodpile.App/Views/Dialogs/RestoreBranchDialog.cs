using Avalonia.Controls;
using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.Views;

public sealed class RestoreBranchDialog : DialogBase
{
    public RestoreBranchDialog(RestoreBranchDialogRequest request)
        : base("Restore as branch", DialogSize.Medium)
    {
        Button? createButton = null;
        var nameBox = new RefNameField(
            request.ExistingBranchNames,
            request.ValidateName,
            text: request.Name,
            acceptChanged: enabled =>
            {
                if (createButton is not null)
                {
                    createButton.IsEnabled = enabled;
                }
            });
        var commit = Caption("Commit", request.Commit.ShortSha, $": {request.Commit.Subject}");
        ToolTip.SetTip(commit, $"{request.Commit.Sha}\n{request.Commit.Subject}");
        var form = Form();
        AddRow(
            form,
            "Branch name",
            Below(nameBox, commit),
            "Name of the new branch (git branch <name> <commit>). Woodpile does not switch to it.");
        SetBody(form);
        AddCancelButton("Cancel", () => Close(null), isDefault: true);
        createButton = AddPrimaryButton(
            "Create branch",
            () =>
            {
                if (nameBox.CanAccept)
                {
                    Close(nameBox.TrimmedName);
                }
            },
            isDefault: false);
        createButton.IsEnabled = false;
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
