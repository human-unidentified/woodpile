using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App.Fakes;

/// <summary>Answers the dialogs from a queue. A dialog with no matching answer fails the test.</summary>
internal sealed class FakeDialogs : IDialogs
{
    /// <summary>The answer for an error dialog: the user closes it.</summary>
    public static readonly object Close = new();

    private readonly Queue<(object? Answer, Func<Task>? WhileOpen)> _answers = new();

    /// <summary>The request of each dialog, in the order of the calls.</summary>
    public List<object> Shown { get; } = [];

    public int UnusedAnswers => _answers.Count;

    /// <param name="whileOpen">What happens in the app before the user answers.</param>
    public void Answer(object? answer, Action? whileOpen = null) =>
        _answers.Enqueue((answer, whileOpen is null ? null : () =>
        {
            whileOpen();
            return Task.CompletedTask;
        }
    ));

    /// <summary>Answers after async work that happens while the dialog is open.</summary>
    public void AnswerAsync(object? answer, Func<Task> whileOpen) => _answers.Enqueue((answer, whileOpen));

    public async Task<FetchDialogResult?> ShowFetchAsync(FetchDialogRequest request) =>
        (FetchDialogResult?)await ShowAsync(request, answer => answer is null or FetchDialogResult);

    public async Task<PushDialogResult?> ShowPushAsync(PushDialogRequest request) =>
        (PushDialogResult?)await ShowAsync(request, answer => answer is null or PushDialogResult);

    public async Task<PullDialogResult?> ShowPullAsync(PullDialogRequest request) =>
        (PullDialogResult?)await ShowAsync(request, answer => answer is null or PullDialogResult);

    public async Task<MergeDialogResult?> ShowMergeAsync(MergeDialogRequest request) =>
        (MergeDialogResult?)await ShowAsync(request, answer => answer is null or MergeDialogResult);

    public async Task<BranchDialogResult?> ShowBranchAsync(BranchDialogRequest request) =>
        (BranchDialogResult?)await ShowAsync(request, answer => answer is null or BranchDialogResult);

    public async Task<CheckoutRemoteDialogResult?> ShowCheckoutRemoteAsync(CheckoutRemoteDialogRequest request) =>
        (CheckoutRemoteDialogResult?)await ShowAsync(request, answer => answer is null or CheckoutRemoteDialogResult);

    public async Task<NewTagDialogResult?> ShowNewTagAsync(NewTagDialogRequest request) =>
        (NewTagDialogResult?)await ShowAsync(request, answer => answer is null or NewTagDialogResult);

    public async Task<DeleteTagDialogResult?> ShowDeleteTagAsync(DeleteTagDialogRequest request) =>
        (DeleteTagDialogResult?)await ShowAsync(request, answer => answer is null or DeleteTagDialogResult);

    public async Task<StashFile?> ShowStashFileAsync(StashFileDialogRequest request) =>
        (StashFile?)await ShowAsync(request, answer => answer is null or StashFile);

    public async Task<StashDialogResult?> ShowStashAsync(StashDialogRequest request) =>
        (StashDialogResult?)await ShowAsync(request, answer => answer is null or StashDialogResult);

    public async Task<WorktreeCreateDialogResult?> ShowWorktreeCreateAsync(WorktreeCreateDialogRequest request) =>
        (WorktreeCreateDialogResult?)await ShowAsync(request, answer => answer is null or WorktreeCreateDialogResult);

    public async Task<DeleteWorktreeDialogResult?> ShowDeleteWorktreeAsync(DeleteWorktreeDialogRequest request) =>
        (DeleteWorktreeDialogResult?)await ShowAsync(request, answer => answer is null or DeleteWorktreeDialogResult);

    public async Task<WorktreeMetadata?> ShowWorktreeLabelsAsync(WorktreeLabelsDialogRequest request) =>
        (WorktreeMetadata?)await ShowAsync(request, answer => answer is null or WorktreeMetadata);

    public async Task<RewriteBackupsDialogResult?> ShowRewriteBackupsAsync(RewriteBackupsDialogRequest request) =>
        (RewriteBackupsDialogResult?)await ShowAsync(request, answer => answer is null or RewriteBackupsDialogResult);

    public async Task<DiscardCopiesDialogResult?> ShowDiscardCopiesAsync(DiscardCopiesDialogRequest request) =>
        (DiscardCopiesDialogResult?)await ShowAsync(request, answer => answer is null or DiscardCopiesDialogResult);

    public async Task<RebasePlan?> ShowInteractiveRebaseAsync(InteractiveRebaseDialogRequest request) =>
        (RebasePlan?)await ShowAsync(request, answer => answer is null or RebasePlan);

    public async Task<SnapshotsDialogResult?> ShowSnapshotsAsync(SnapshotsDialogRequest request) =>
        (SnapshotsDialogResult?)await ShowAsync(request, answer => answer is null or SnapshotsDialogResult);

    public async Task<LostFoundDialogResult?> ShowLostFoundAsync(LostFoundDialogRequest request) =>
        (LostFoundDialogResult?)await ShowAsync(request, answer => answer is null or LostFoundDialogResult);

    public async Task<string?> ShowRestoreBranchAsync(RestoreBranchDialogRequest request) =>
        (string?)await ShowAsync(request, answer => answer is null or string);

    public async Task<string?> ShowCommitMessageAsync(CommitMessageDialogRequest request) =>
        (string?)await ShowAsync(request, answer => answer is null or string);

    public async Task<string?> ShowRecentRepositoriesAsync(RecentRepositoriesDialogRequest request) =>
        (string?)await ShowAsync(request, answer => answer is null or string);

    public async Task<OpenRepositoryDialogResult?> ShowOpenRepositoryAsync(OpenRepositoryDialogRequest request) =>
        (OpenRepositoryDialogResult?)await ShowAsync(request, answer => answer is null or OpenRepositoryDialogResult);

    public async Task<CommitGuardDialogResult?> ShowCommitGuardAsync(CommitGuardDialogRequest request) =>
        (CommitGuardDialogResult?)await ShowAsync(request, answer => answer is null or CommitGuardDialogResult);

    public Task ShowDiffPreviewAsync(DiffPreviewDialogRequest request) =>
        ShowAsync(request, answer => answer == Close);

    public Task ShowDiffWindowAsync(DiffWindowDialogRequest request) =>
        ShowAsync(request, answer => answer == Close);

    public async Task<string?> ShowBranchCompareAsync(BranchCompareDialogRequest request) =>
        (string?)await ShowAsync(request, answer => answer is null or string);

    public async Task<bool> ConfirmAsync(ConfirmRequest request) =>
        (bool)(await ShowAsync(request, answer => answer is bool))!;

    public async Task<ConfirmOptionResult> ConfirmOptionAsync(ConfirmOptionRequest request) =>
        (ConfirmOptionResult)(await ShowAsync(request, answer => answer is ConfirmOptionResult))!;

    public async Task<string?> PickSaveFileAsync(SaveFileDialogRequest request) =>
        (string?)await ShowAsync(request, answer => answer is null or string);

    public Task ShowErrorAsync(string title, string message) =>
        ShowAsync(new ShownError(title, message), answer => answer == Close);

    private async Task<object?> ShowAsync(object request, Func<object?, bool> fits)
    {
        Shown.Add(request);
        if (!_answers.TryDequeue(out var next) || !fits(next.Answer))
        {
            Assert.Fail($"Unexpected dialog: {request}");
        }

        if (next.WhileOpen is not null)
        {
            await next.WhileOpen();
        }

        return next.Answer;
    }
}
