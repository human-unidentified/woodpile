using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;

namespace Woodpile.App.Views;

/// <param name="owner">Read for each dialog: the view models exist before the main window.</param>
public sealed class AvaloniaDialogs(Func<Window?> owner) : IDialogs
{
    private Window Owner => owner() ?? throw new InvalidOperationException("The main window does not exist yet.");

    public Task<string?> ShowRecentRepositoriesAsync(RecentRepositoriesDialogRequest request) =>
        new RecentRepositoriesDialog(request).ShowDialog<string?>(Owner);

    public Task<OpenRepositoryDialogResult?> ShowOpenRepositoryAsync(OpenRepositoryDialogRequest request) =>
        new OpenRepositoryDialog(request).ShowDialog<OpenRepositoryDialogResult?>(Owner);

    public Task<FetchDialogResult?> ShowFetchAsync(FetchDialogRequest request) =>
        new FetchDialog(request.FetchAllRemotes, request.Prune, request.FetchAllTags, request.ForceTags)
            .ShowDialog<FetchDialogResult?>(Owner);

    public Task<PushDialogResult?> ShowPushAsync(PushDialogRequest request) =>
        new PushDialog(request).ShowDialog<PushDialogResult?>(Owner);

    public Task<PullDialogResult?> ShowPullAsync(PullDialogRequest request) =>
        new PullDialog(request).ShowDialog<PullDialogResult?>(Owner);

    public Task<MergeDialogResult?> ShowMergeAsync(MergeDialogRequest request) =>
        new MergeDialog(request).ShowDialog<MergeDialogResult?>(Owner);

    public Task<BranchDialogResult?> ShowBranchAsync(BranchDialogRequest request) =>
        new BranchDialog(
            request.SelectedShortSha,
            request.SelectedSubject,
            request.StartBranch,
            request.StartLabelText,
            request.ExistingBranchNames,
            request.ValidateName).ShowDialog<BranchDialogResult?>(Owner);

    public Task<CheckoutRemoteDialogResult?> ShowCheckoutRemoteAsync(CheckoutRemoteDialogRequest request) =>
        new CheckoutRemoteDialog(
            request.RemoteBranchName,
            request.InitialLocalBranch,
            request.ExistingLocalBranches,
            request.ValidateName,
            request.Worktrees).ShowDialog<CheckoutRemoteDialogResult?>(Owner);

    public Task<NewTagDialogResult?> ShowNewTagAsync(NewTagDialogRequest request) =>
        new NewTagDialog(
            request.ShortSha,
            request.Subject,
            request.PushRemote,
            request.ExistingTagNames,
            request.ValidateName).ShowDialog<NewTagDialogResult?>(Owner);

    public Task<DeleteTagDialogResult?> ShowDeleteTagAsync(DeleteTagDialogRequest request) =>
        new DeleteTagDialog(request.TagName, request.RemoteName).ShowDialog<DeleteTagDialogResult?>(Owner);

    public Task<StashFile?> ShowStashFileAsync(StashFileDialogRequest request) =>
        new StashFileDialog(request).ShowDialog<StashFile?>(Owner);

    public Task<StashDialogResult?> ShowStashAsync(StashDialogRequest request) =>
        new StashDialog().ShowDialog<StashDialogResult?>(Owner);

    public Task<WorktreeCreateDialogResult?> ShowWorktreeCreateAsync(WorktreeCreateDialogRequest request) =>
        new WorktreeCreateDialog(
            request.MainPath,
            request.CurrentBranch,
            request.LocalBranches,
            request.SelectedCommitSha,
            request.PreselectedBranch,
            request.PathTemplate,
            request.InitSubmodules,
            request.OpenInVsCode,
            request.EditorCommand,
            request.ValidateName).ShowDialog<WorktreeCreateDialogResult?>(Owner);

    public Task<DeleteWorktreeDialogResult?> ShowDeleteWorktreeAsync(DeleteWorktreeDialogRequest request) =>
        new DeleteWorktreeDialog(
            request.Name,
            request.Path,
            request.ChangesCount,
            request.BranchName,
            request.BranchMerged,
            request.BaseBranch,
            request.IsLocked,
            request.DetachedBackup,
            request.FolderExists,
            request.Submodules,
            request.HasSubmoduleRemains,
            request.IgnoredExample).ShowDialog<DeleteWorktreeDialogResult?>(Owner);

    public Task<WorktreeMetadata?> ShowWorktreeLabelsAsync(WorktreeLabelsDialogRequest request) =>
        new WorktreeMetadataDialog(request.Current).ShowDialog<WorktreeMetadata?>(Owner);

    public Task<RewriteBackupsDialogResult?> ShowRewriteBackupsAsync(RewriteBackupsDialogRequest request) =>
        new RewriteBackupsDialog(request).ShowDialog<RewriteBackupsDialogResult?>(Owner);

    public Task<RebasePlan?> ShowInteractiveRebaseAsync(InteractiveRebaseDialogRequest request) =>
        new InteractiveRebaseDialog(request.ViewModel).ShowDialog<RebasePlan?>(Owner);

    public Task<DiscardCopiesDialogResult?> ShowDiscardCopiesAsync(DiscardCopiesDialogRequest request) =>
        new DiscardCopiesDialog(request).ShowDialog<DiscardCopiesDialogResult?>(Owner);

    public Task<SnapshotsDialogResult?> ShowSnapshotsAsync(SnapshotsDialogRequest request) =>
        new SnapshotsDialog(request).ShowDialog<SnapshotsDialogResult?>(Owner);

    public Task<LostFoundDialogResult?> ShowLostFoundAsync(LostFoundDialogRequest request) =>
        new LostFoundDialog(request).ShowDialog<LostFoundDialogResult?>(Owner);

    public Task<string?> ShowRestoreBranchAsync(RestoreBranchDialogRequest request) =>
        new RestoreBranchDialog(request).ShowDialog<string?>(Owner);

    public Task<string?> ShowCommitMessageAsync(CommitMessageDialogRequest request) =>
        new CommitMessageDialog(request).ShowDialog<string?>(Owner);

    public Task<CommitGuardDialogResult?> ShowCommitGuardAsync(CommitGuardDialogRequest request) =>
        new CommitGuardDialog(request).ShowDialog<CommitGuardDialogResult?>(Owner);

    public Task ShowDiffPreviewAsync(DiffPreviewDialogRequest request) =>
        new DiffPreviewDialog(request.Title, request.Header, request.Lines, request.ShowAnyway).ShowDialog(Owner);

    public Task ShowDiffWindowAsync(DiffWindowDialogRequest request) =>
        new DiffPreviewDialog(request.Title, request.Header, request.Diff).ShowDialog(Owner);

    public Task<string?> ShowBranchCompareAsync(BranchCompareDialogRequest request) =>
        new BranchCompareDialog(request).ShowDialog<string?>(Owner);

    public Task<bool> ConfirmAsync(ConfirmRequest request) =>
        new ConfirmDialog(request.Title, request.Question, request.Detail, request.ConfirmText, request.Dangerous, request.Items)
            .ShowDialog<bool>(Owner);

    public async Task<ConfirmOptionResult> ConfirmOptionAsync(ConfirmOptionRequest request)
    {
        var dialog = new ConfirmDialog(
            request.Title,
            request.Question,
            request.Detail,
            request.ConfirmText,
            request.Dangerous,
            request.Items,
            request.Option,
            request.BlockedReason,
            request.ReadBlockedReason,
            cancelText: request.CancelText,
            cancelIsDefault: request.CancelIsDefault);
        var confirmed = await dialog.ShowDialog<bool>(Owner);
        return new ConfirmOptionResult(confirmed, !dialog.HasOption || dialog.IsOptionChecked);
    }

    public async Task<string?> PickSaveFileAsync(SaveFileDialogRequest request)
    {
        var storage = Owner.StorageProvider;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = request.Title,
            SuggestedFileName = request.SuggestedFileName,
        });
        return file?.TryGetLocalPath();
    }

    public Task ShowErrorAsync(string title, string message) => new ErrorDialog(title, message).ShowDialog(Owner);
}
