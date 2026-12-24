using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.Themes;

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
        bool isLocked = false,
        string? detachedBackup = null,
        bool folderExists = true)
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
            Classes = { "caption", "warn" },
        };

        SetBody(new StackPanel
        {
            Spacing = UiTokens.Space(12),
            Children =
            {
                new TextBlock
                {
                    Text = $"Delete worktree '{name}'?",
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "heading" },
                },
                new TextBlock
                {
                    Text = !folderExists
                        ? "The folder of this worktree is already gone. Only its entry in git is deleted."
                        : dirty
                            ? $"This worktree has {FormatChanges(changesCount)}."
                            : "This worktree has no local changes.",
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock
                {
                    Text = "This worktree is locked.",
                    IsVisible = isLocked,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "warn" },
                },
                new TextBlock
                {
                    Text = $"This worktree is on a detached HEAD, and no branch or tag has its last commits. Woodpile keeps them in Actions > Backups as {detachedBackup}.",
                    IsVisible = detachedBackup is not null,
                    TextWrapping = TextWrapping.Wrap,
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
