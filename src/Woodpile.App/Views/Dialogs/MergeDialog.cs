using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;
using Woodpile.App.Themes;

namespace Woodpile.App.Views;

public sealed class MergeDialog : DialogBase
{
    public MergeDialog(MergeDialogRequest request)
        : base("Confirm Merge", DialogSize.Small)
    {
        SetContext("Merge", request.SourceLabel);
        var noFastForwardBox = Option(
            "Create a new commit even if fast-forward is possible",
            "Records the merge in a separate commit.",
            false,
            "Always creates a merge commit, also when a fast-forward is possible (git merge --no-ff).");
        var squashBox = Option(
            "Squash the changes into one commit",
            "Stages the changes but does not commit. You write the commit message. The merge is not recorded.",
            false,
            "Stages the changes for you to commit (git merge --squash).");
        squashBox.IsCheckedChanged += (_, _) =>
        {
            var squash = squashBox.IsChecked == true;
            if (squash)
            {
                noFastForwardBox.IsChecked = false;
            }

            noFastForwardBox.IsEnabled = !squash;
        };
        var body = new StackPanel
        {
            Spacing = UiTokens.Space(24),
            Children =
            {
                Caption("Into the current branch", request.CurrentBranch),
                Options(noFastForwardBox, squashBox),
            },
        };
        if (request.ConflictFiles is { Count: > 0 } conflicts)
        {
            body.Children.Add(ConflictWarning(conflicts));
        }

        SetBody(body);
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Merge", () => Close(new MergeDialogResult(ReadMode(noFastForwardBox, squashBox))));
    }

    private static Border ConflictWarning(IReadOnlyList<string> files)
    {
        var warning = CreateWarning(new TextBlock
        {
            Text = ConflictPreviewText.Merge(files),
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 4,
            Classes = { "caption" },
        });
        ToolTip.SetTip(warning, ConflictPreviewText.List(files));
        warning.IsVisible = true;
        return warning;
    }

    private static MergeMode ReadMode(CheckBox noFastForwardBox, CheckBox squashBox) =>
        squashBox.IsChecked == true ? MergeMode.Squash
        : noFastForwardBox.IsChecked == true ? MergeMode.NoFastForward
        : MergeMode.Default;
}
