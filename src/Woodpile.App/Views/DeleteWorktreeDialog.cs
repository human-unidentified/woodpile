using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class DeleteWorktreeDialog : DialogBase
{
    public DeleteWorktreeDialog(
        string name,
        string path,
        int changesCount,
        string? branchName,
        bool branchMerged,
        string baseBranch,
        bool isLocked = false)
        : base("Delete worktree", DialogSize.Small)
    {
        SetContext("Path", path, mono: true);
        var dirty = changesCount > 0;
        var forceBox = WithHint(new CheckBox
        {
            Content = dirty
                ? $"Delete anyway (discard {FormatChanges(changesCount)})"
                : "Delete anyway (--force)",
            IsVisible = dirty,
            IsChecked = false,
        }, "Removes the worktree folder with its uncommitted changes. The changes are lost.");
        var hasBranch = !string.IsNullOrWhiteSpace(branchName);
        var branchBox = WithHint(new CheckBox
        {
            Content = hasBranch ? $"Delete branch '{branchName}' too" : "Delete branch too",
            IsVisible = hasBranch && branchMerged,
            IsChecked = false,
        }, "Also deletes the worktree's local branch after removing the worktree (git branch -d <branch>).");
        var branchNote = new TextBlock
        {
            Text = hasBranch && !branchMerged
                ? $"Branch '{branchName}' is not merged into '{baseBranch}' and will be kept."
                : string.Empty,
            IsVisible = hasBranch && !branchMerged,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ResourceBrush("WpWarnBrush"),
            FontSize = ResourceDouble("UiFont12", 12),
        };

        SetBody(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = $"Delete worktree '{name}'?",
                    FontSize = ResourceDouble("UiFont13", 13),
                    FontWeight = FontWeight.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock
                {
                    Text = dirty
                        ? $"This worktree has {FormatChanges(changesCount)}."
                        : "This worktree has no local changes.",
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock
                {
                    Text = "This worktree is locked.",
                    IsVisible = isLocked,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = ResourceBrush("WpWarnBrush"),
                },
                forceBox,
                branchBox,
                branchNote,
            },
        });
        var cancelButton = AddCancelButton("Cancel", () => Close(null), isDefault: true);
        var deleteButton = AddDangerButton("Delete", () => Close(new DeleteWorktreeDialogResult(
            forceBox.IsChecked == true,
            branchBox.IsChecked == true)));
        deleteButton.IsEnabled = !dirty;
        forceBox.IsCheckedChanged += (_, _) => deleteButton.IsEnabled = !dirty || forceBox.IsChecked == true;
        Opened += (_, _) => cancelButton.Focus();
    }

    private static string FormatChanges(int count) => count == 1 ? "1 changed file" : $"{count} changed files";
}
