using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;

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
        bool folderExists = true,
        IReadOnlyList<WorktreeSubmodule>? submodules = null,
        bool hasSubmoduleRemains = false,
        string? ignoredExample = null)
        : base("Delete worktree", DialogSize.Small)
    {
        SetContext("Path", path, mono: true);
        var dirty = changesCount > 0;
        submodules ??= [];
        var needsForce = dirty || submodules.Count > 0 || hasSubmoduleRemains;
        string[] discarded =
        [
            .. dirty ? [FormatChanges(changesCount)] : Array.Empty<string>(),
            .. submodules.Count > 0 ? [Count(submodules.Count, "submodule")] : Array.Empty<string>(),
        ];
        var forceBox = Option(
            discarded.Length > 0 ? $"Delete anyway (discard {string.Join(" and ", discarded)})" : "Delete anyway (--force)",
            null,
            false,
            "Removes the worktree folder with its uncommitted changes and its submodules. They are lost (git worktree remove --force).");
        forceBox.IsVisible = needsForce;
        var submoduleList = ItemsBox(submodules, CreateSubmoduleItem);
        submoduleList.IsVisible = submodules.Count > 0;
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
                        ? "The folder of this worktree is already gone." + (submodules.Count == 0 ? " Only its entry in git is deleted." : string.Empty)
                        : dirty
                            ? $"This worktree has {FormatChanges(changesCount)}."
                            : "This worktree has no local changes.",
                    // "git status" does not show the ignored files in a submodule.
                    IsVisible = !folderExists || dirty || submodules.Count == 0,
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
                new TextBlock
                {
                    Text = (folderExists
                        ? "These submodules are deleted too, with their git folders and all files in them."
                        : "The git folders of these submodules still exist and are deleted too.")
                        + " Their commits, branches and stashes that are only in this worktree will be lost.",
                    IsVisible = submodules.Count > 0,
                    TextWrapping = TextWrapping.Wrap,
                },
                submoduleList,
                new TextBlock
                {
                    Text = "git deletes this worktree only with --force, because it finds traces of a submodule here. Woodpile found no submodule repository that would be lost.",
                    IsVisible = hasSubmoduleRemains,
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock
                {
                    Text = $"Ignored files are deleted too, for example {ignoredExample}.",
                    IsVisible = ignoredExample is not null,
                    TextWrapping = TextWrapping.Wrap,
                },
                forceBox,
                branchBox,
                branchNote,
            },
        });
        AddCancelButton("Cancel", () => Close(null), isDefault: true);
        var deleteButton = AddDangerButton("Delete", () => Close(new DeleteWorktreeDialogResult(
            forceBox.IsChecked == true,
            branchBox.IsChecked == true)));
        deleteButton.IsEnabled = !needsForce;
        forceBox.IsCheckedChanged += (_, _) => deleteButton.IsEnabled = !needsForce || forceBox.IsChecked == true;
    }

    private static string FormatChanges(int count) => Count(count, "changed file");

    private static Control CreateSubmoduleItem(WorktreeSubmodule submodule)
    {
        string[] lost =
        [
            .. submodule.CommitsOnNoRemoteBranch is > 0 and var commits ? [Count(commits, "commit") + " on no remote branch"] : Array.Empty<string>(),
            .. submodule.Stashes > 0 ? [Count(submodule.Stashes, "stash", "stashes")] : Array.Empty<string>(),
        ];
        // The path wraps and is never cut. The counts have their own line, so they stay visible.
        var item = new StackPanel
        {
            Children = { new TextBlock { Text = submodule.Path, TextWrapping = TextWrapping.Wrap, Classes = { "mono", "text" } } },
        };
        if (lost.Length > 0)
        {
            item.Children.Add(new TextBlock
            {
                Text = string.Join(", ", lost),
                TextWrapping = TextWrapping.Wrap,
                Classes = { "caption", "muted" },
            });
        }

        return item;
    }

    private static string Count(int count, string one, string? many = null) => count == 1 ? $"1 {one}" : $"{count} {many ?? one + "s"}";
}
