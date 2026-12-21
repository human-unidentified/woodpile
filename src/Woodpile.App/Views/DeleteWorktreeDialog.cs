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
        var forceBox = Option(
            dirty
                ? $"Delete anyway (discard {FormatChanges(changesCount)})"
                : "Delete anyway (--force)",
            null,
            false,
            "Removes the worktree folder with its uncommitted changes. The changes are lost.");
        forceBox.IsVisible = dirty;
        var hasBranch = !string.IsNullOrWhiteSpace(branchName);
        var branchBox = Option(
            hasBranch ? $"Delete branch '{branchName}' too" : "Delete branch too",
            null,
            false,
            "Also deletes the worktree's local branch after removing the worktree (git branch -d <branch>).");
        branchBox.IsVisible = hasBranch && branchMerged;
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
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = $"Delete worktree '{name}'?",
                    FontSize = ResourceDouble("UiFont16", 16),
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
