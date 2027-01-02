using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    private RewriteEligibility? _selectedRewriteEligibility;

    [ObservableProperty]
    private bool _canRewriteSelectedCommit;

    [ObservableProperty]
    private bool _canExecuteRewriteOperations;

    [ObservableProperty]
    private bool _canExecuteFixupSelectedCommit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRewriteBlockedReason))]
    private string _rewriteBlockedReason = string.Empty;

    public bool HasRewriteBlockedReason => RewriteBlockedReason.Length > 0;

    public RewriteEligibility? GetCachedRewriteEligibility(HistoryRow row) =>
        string.Equals(CommitDetails.SelectedCommit?.Sha, row.Sha, StringComparison.Ordinal) ? _selectedRewriteEligibility : null;

    private void StartEligibilityCheck(HistoryRow row)
    {
        ResetEligibility();
        var cancellation = new CancellationTokenSource();
        _eligibilityCancellation = cancellation;
        _ = LoadEligibilityAsync(row, cancellation, cancellation.Token);
    }

    private void ResetEligibility()
    {
        _selectedRewriteEligibility = null;
        UpdateRewriteState();
    }

    private void UpdateRewriteState()
    {
        var eligibility = _selectedRewriteEligibility;
        if (eligibility is null)
        {
            CanRewriteSelectedCommit = false;
            CanExecuteRewriteOperations = false;
            CanExecuteFixupSelectedCommit = false;
            RewriteBlockedReason = string.Empty;
            return;
        }

        var repositoryReason = DisabledActionRules.RewriteBlockedReason(HasOperationBanner);
        var canExecute = eligibility.CanRewrite && repositoryReason is null;
        CanRewriteSelectedCommit = eligibility.CanRewrite;
        CanExecuteRewriteOperations = canExecute;
        CanExecuteFixupSelectedCommit = canExecute && !eligibility.IsRoot;
        RewriteBlockedReason = eligibility.CanRewrite
            ? repositoryReason ?? string.Empty
            : eligibility.Reason ?? string.Empty;
    }

    public RewriteOperationResult? LastRewriteResult { get; private set; }

    public Task<string?> CreateStashAsync(string? message, bool includeUntracked, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new StashOps(Session.Runner).CreateAsync(RepoPath, message, includeUntracked, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> ApplyStashAsync(string stashRef, Action<string>? onOutput = null, string? expectedSha = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            async token =>
            {
                await new StashOps(Session.Runner).ApplyAsync(RepoPath, stashRef, onOutput, expectedSha, cancellationToken: token);
            },
            cancellationToken);

    public Task<string?> PopStashAsync(string stashRef, Action<string>? onOutput = null, string? expectedSha = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            async token =>
            {
                await new StashOps(Session.Runner).PopAsync(RepoPath, stashRef, onOutput, expectedSha, cancellationToken: token);
            },
            cancellationToken);

    public Task<string?> DropStashAsync(string stashRef, Action<string>? onOutput = null, string? expectedSha = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new StashOps(Session.Runner).DropAsync(RepoPath, stashRef, onOutput, expectedSha, cancellationToken: token),
            cancellationToken);

    public Task<string?> RestoreStashFileAsync(
        StashEntry entry,
        StashFile file,
        bool replace,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new StashOps(Session.Runner).RestoreFileAsync(RepoPath, entry.RefName, entry.Sha, file, replace, onOutput, token),
            cancellationToken);

    public Task<RewordCheck> ReadRewordCheckAsync(string sha) =>
        new RewriteOps(Session.Runner).ReadRewordCheckAsync(RepoPath, sha);

    public Task<string?> ReadHistoryEditBlockAsync(string sha, RewriteAction action) =>
        new RewriteOps(Session.Runner).ReadHistoryEditBlockAsync(RepoPath, sha, action);

    public Task<string?> RewordCommitAsync(string sha, string message, string executablePath, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteRewriteOperationAsync(token => new RewriteOps(Session.Runner).RewordAsync(RepoPath, sha, message, executablePath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> FixupCommitAsync(string sha, string executablePath, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteRewriteOperationAsync(token => new RewriteOps(Session.Runner).FixupAsync(RepoPath, sha, executablePath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> DropCommitAsync(string sha, string executablePath, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteRewriteOperationAsync(token => new RewriteOps(Session.Runner).DropAsync(RepoPath, sha, executablePath, onOutput, cancellationToken: token), cancellationToken);

    public Task<RewriteEligibility> CheckRewriteEligibilityAsync(HistoryRow row, CancellationToken cancellationToken = default) =>
        new RewriteOps(Session.Runner).CheckEligibilityAsync(RepoPath, row.Sha, cancellationToken);

    internal async Task<string?> ExecuteRewriteOperationAsync(
        Func<CancellationToken, Task<RewriteOperationResult>> action,
        CancellationToken cancellationToken)
    {
        LastRewriteResult = null;
        RewriteOperationResult? result = null;
        var error = await ExecuteAndRefreshAsync(
            async token =>
            {
                result = await action(token);
                LastRewriteResult = result;
            },
            cancellationToken);
        return error ?? result?.AutostashConflictMessage;
    }

    public Task<IReadOnlyList<RewriteBackup>> GetRewriteBackupsAsync() =>
        new RewriteOps(Session.Runner).ListBackupsAsync(RepoPath, LifetimeToken);

    public async Task<string?> ReadRestoreBlockedReasonAsync()
    {
        try
        {
            return await new RewriteOps(Session.Runner).ReadRestoreBlockedReasonAsync(RepoPath);
        }
        catch (GitException)
        {
            // The git layer checks again before it changes anything.
            return null;
        }
    }

    public Task<RestoreScan> ScanRestoreAsync(string backupRef, bool stashLocalChanges, CancellationToken cancellationToken = default) =>
        new RewriteOps(Session.Runner).ScanRestoreAsync(RepoPath, backupRef, stashLocalChanges, cancellationToken);

    public async Task<string?> ReadRestoreRefusalAsync(string backupRef, bool stashLocalChanges)
    {
        try
        {
            return (await ScanRestoreAsync(backupRef, stashLocalChanges)).Refusal;
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException)
        {
            // The git layer checks again before it changes anything.
            return null;
        }
    }

    public Task<bool> HasLocalChangesAsync() =>
        new RewriteOps(Session.Runner).HasLocalChangesAsync(RepoPath);

    public Task<string?> UndoRewriteAsync(
        string backupRef,
        bool stashLocalChanges,
        Action<string> onStashed,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(async token =>
        {
            await new RewriteOps(Session.Runner).UndoBackupAsync(RepoPath, backupRef, stashLocalChanges, onStashed, onOutput, token);
        }, cancellationToken);

    public Task<string?> RestoreRefBackupAsync(string backupRef, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RewriteOps(Session.Runner).RestoreRefBackupAsync(RepoPath, backupRef, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> DeleteRewriteBackupAsync(string backupRef, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RewriteOps(Session.Runner).DeleteBackupAsync(RepoPath, backupRef, token), cancellationToken);

    public Task<string?> DeleteRewriteBackupsAsync(IReadOnlyList<string> backupRefs, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(async token =>
        {
            var operations = new RewriteOps(Session.Runner);
            foreach (var backupRef in backupRefs)
            {
                await operations.DeleteBackupAsync(RepoPath, backupRef, token);
                onOutput?.Invoke($"Deleted {backupRef}\n");
            }
        }, cancellationToken);

    private void CancelEligibilityCheck()
    {
        _eligibilityCancellation?.Cancel();
        _eligibilityCancellation?.Dispose();
        _eligibilityCancellation = null;
    }

    private async Task LoadEligibilityAsync(
        HistoryRow row,
        CancellationTokenSource cancellation,
        CancellationToken token)
    {
        try
        {
            await Task.Delay(EligibilityDebounceMs, token).ConfigureAwait(false);
            var eligibility = await CheckRewriteEligibilityAsync(row, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            await _ui.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested
                    || !ReferenceEquals(_eligibilityCancellation, cancellation)
                    || !string.Equals(CommitDetails.SelectedSha, row.Sha, StringComparison.Ordinal))
                {
                    return;
                }

                _selectedRewriteEligibility = eligibility;
                UpdateRewriteState();
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException)
        {
        }
    }
}
