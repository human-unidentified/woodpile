using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

/// <summary>The dialogs that a view model can open over the main window.</summary>
public interface IDialogs
{
    Task<FetchDialogResult?> ShowFetchAsync(FetchDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<PushDialogResult?> ShowPushAsync(PushDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<PullDialogResult?> ShowPullAsync(PullDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<MergeDialogResult?> ShowMergeAsync(MergeDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<BranchDialogResult?> ShowBranchAsync(BranchDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<CheckoutRemoteDialogResult?> ShowCheckoutRemoteAsync(CheckoutRemoteDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<NewTagDialogResult?> ShowNewTagAsync(NewTagDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<DeleteTagDialogResult?> ShowDeleteTagAsync(DeleteTagDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<StashDialogResult?> ShowStashAsync(StashDialogRequest request);

    /// <returns>The file to restore, or null.</returns>
    Task<StashFile?> ShowStashFileAsync(StashFileDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<WorktreeCreateDialogResult?> ShowWorktreeCreateAsync(WorktreeCreateDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<DeleteWorktreeDialogResult?> ShowDeleteWorktreeAsync(DeleteWorktreeDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<WorktreeMetadata?> ShowWorktreeLabelsAsync(WorktreeLabelsDialogRequest request);

    /// <returns>Null when the user closes the dialog.</returns>
    Task<RewriteBackupsDialogResult?> ShowRewriteBackupsAsync(RewriteBackupsDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<RebasePlan?> ShowInteractiveRebaseAsync(InteractiveRebaseDialogRequest request);

    /// <returns>Null when the user closes the dialog.</returns>
    Task<DiscardCopiesDialogResult?> ShowDiscardCopiesAsync(DiscardCopiesDialogRequest request);

    /// <returns>Null when the user closes the dialog.</returns>
    Task<SnapshotsDialogResult?> ShowSnapshotsAsync(SnapshotsDialogRequest request);

    /// <returns>Null when the user closes the dialog.</returns>
    Task<LostFoundDialogResult?> ShowLostFoundAsync(LostFoundDialogRequest request);

    /// <returns>The branch name, or null when the user cancels.</returns>
    Task<string?> ShowRestoreBranchAsync(RestoreBranchDialogRequest request);

    /// <returns>Null when the user cancels.</returns>
    Task<string?> ShowCommitMessageAsync(CommitMessageDialogRequest request);

    /// <returns>Null when the user cancels, so nothing is committed.</returns>
    Task<CommitGuardDialogResult?> ShowCommitGuardAsync(CommitGuardDialogRequest request);

    Task ShowDiffPreviewAsync(DiffPreviewDialogRequest request);

    Task ShowDiffWindowAsync(DiffWindowDialogRequest request);

    /// <returns>The SHA of the commit that the user chose, or null when the dialog is closed.</returns>
    Task<string?> ShowBranchCompareAsync(BranchCompareDialogRequest request);

    /// <returns>The path of the chosen repository, or null when the user cancels.</returns>
    Task<string?> ShowRecentRepositoriesAsync(RecentRepositoriesDialogRequest request);

    Task<OpenRepositoryDialogResult?> ShowOpenRepositoryAsync(OpenRepositoryDialogRequest request);

    Task<bool> ConfirmAsync(ConfirmRequest request);

    Task<ConfirmOptionResult> ConfirmOptionAsync(ConfirmOptionRequest request);

    /// <summary>Opens the system save picker.</summary>
    /// <returns>The full path chosen by the user, or null when the user cancels.</returns>
    Task<string?> PickSaveFileAsync(SaveFileDialogRequest request);

    Task ShowErrorAsync(string title, string message);
}
