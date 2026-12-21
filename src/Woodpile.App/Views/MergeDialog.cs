using Avalonia.Controls;
using Woodpile.Git.Ops;
using Woodpile.App.Themes;

namespace Woodpile.App.Views;

public sealed class MergeDialog : DialogBase
{
    public MergeDialog(string branchName, string currentBranch)
        : base("Confirm Merge", DialogSize.Small)
    {
        SetContext("Merge", branchName);
        var noFastForwardBox = Option(
            "Create a new commit even if fast-forward is possible",
            "Keeps the history of the branch visible as a merge commit.",
            false,
            "Always creates a merge commit, also when a fast-forward is possible (git merge --no-ff).");
        var squashBox = Option(
            "Squash the changes into one commit",
            "Stages the changes but does not commit. You write the commit message. The merge is not recorded.",
            false,
            "Stages the changes of the branch and leaves the commit to you. No merge commit is created (git merge --squash).");
        squashBox.IsCheckedChanged += (_, _) =>
        {
            var squash = squashBox.IsChecked == true;
            if (squash)
            {
                noFastForwardBox.IsChecked = false;
            }

            noFastForwardBox.IsEnabled = !squash;
        };
        SetBody(new StackPanel
        {
            Spacing = UiTokens.Space(24),
            Children =
            {
                Caption("Into the current branch", currentBranch),
                Options(noFastForwardBox, squashBox),
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Merge", () => Close(new MergeDialogResult(ReadMode(noFastForwardBox, squashBox))));
    }

    private static MergeMode ReadMode(CheckBox noFastForwardBox, CheckBox squashBox) =>
        squashBox.IsChecked == true ? MergeMode.Squash
        : noFastForwardBox.IsChecked == true ? MergeMode.NoFastForward
        : MergeMode.Default;
}
