using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    [ObservableProperty]
    private ObservableCollection<FileChangeItem> _stagedChanges = [];

    [ObservableProperty]
    private ObservableCollection<FileChangeItem> _unstagedChanges = [];

    [ObservableProperty]
    private bool _isChangesView;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWorkingCopyClean))]
    [NotifyPropertyChangedFor(nameof(ShowChangesPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ShowChangesLists))]
    private bool _hasStagedChanges;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWorkingCopyClean))]
    [NotifyPropertyChangedFor(nameof(ShowChangesPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ShowChangesLists))]
    private bool _hasUnstagedChanges;

    public bool IsWorkingCopyClean => !HasStagedChanges && !HasUnstagedChanges;

    public bool ShowChangesPlaceholder => IsWorkingCopyClean && !Amend && !HasOperationBanner;

    public bool ShowChangesLists => !ShowChangesPlaceholder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AmendBlockedReason))]
    [NotifyPropertyChangedFor(nameof(CanAmendLastCommit))]
    private bool _hasNoCommits;

    public string? AmendBlockedReason => DisabledActionRules.AmendBlockedReason(HasNoCommits);

    public bool CanAmendLastCommit => AmendBlockedReason is null;

    // A switch to a new orphan branch turns the check box off, so the user could not clear it.
    partial void OnHasNoCommitsChanged(bool value) => Amend &= !value;

    public string CleanPlaceholderSubtitle => HasAhead
        ? Ahead == 1 ? "1 commit to push." : $"{Ahead} commits to push."
        : "The working copy is clean.";

    [ObservableProperty]
    private string _stagedHeader = "STAGED";

    [ObservableProperty]
    private string _unstagedHeader = "UNSTAGED";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedChange))]
    [NotifyPropertyChangedFor(nameof(CanDiscardSelectedChange))]
    [NotifyPropertyChangedFor(nameof(SelectedChangeActionLabel))]
    private FileChangeItem? _selectedChange;

    public bool HasSelectedChange => SelectedChange is not null;

    public string? SelectedDiscardBlockedReason =>
        DisabledActionRules.DiscardBlockedReason(false, anyFileInConflict: SelectedChanges.Any(change => change.Status == 'U'));

    public bool CanDiscardSelectedChange => HasSelectedChange && SelectedDiscardBlockedReason is null;

    [ObservableProperty]
    private int _selectedChangeCount;

    public string SelectedChangeActionLabel
    {
        get
        {
            var action = SelectedChange?.IsStaged == true ? "Unstage" : "Stage";
            var count = Math.Max(1, SelectedChangeCount);
            return count > 1 ? $"{action} {count} files" : $"{action} file";
        }
    }

    partial void OnSelectedChangeCountChanged(int value) => OnPropertyChanged(nameof(SelectedChangeActionLabel));

    [ObservableProperty]
    private bool _selectedChangesAllUntracked;

    public string SelectedDiscardActionLabel => SelectedChangesAllUntracked ? "Delete" : "Discard";

    [ObservableProperty]
    private bool _hasSubmoduleChanges;

    [ObservableProperty]
    private string _commitMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChangesPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ShowChangesLists))]
    private bool _amend;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommitAsText))]
    [NotifyPropertyChangedFor(nameof(IsIdentityMissing))]
    private CommitIdentity? _commitIdentity;

    public string CommitAsText => CommitIdentity is { IsComplete: true } identity
        ? $"Commit as {identity.Name} <{identity.Email}>"
        : string.Empty;

    public bool IsIdentityMissing => CommitIdentity is { IsComplete: false };

    public void ShowWorkspace(bool changes)
    {
        CloseBlame();
        CloseFileHistory();
        IsChangesView = changes;
    }

    partial void OnIsChangesViewChanged(bool value)
    {
        if (value)
        {
            _ui.Observe(LoadCommitIdentityAsync(), "Load commit identity");
        }
    }

    private async Task LoadCommitIdentityAsync()
    {
        try
        {
            CommitIdentity = await new CommitOps(Session.Runner).ReadIdentityAsync(RepoPath);
        }
        catch (GitException)
        {
        }
    }

    [ObservableProperty]
    private bool _bypassHooks;

    [ObservableProperty]
    private bool _signOff;

    [ObservableProperty]
    private string _subjectLengthText = "0/72";

    [ObservableProperty]
    private int _subjectLimit = 72;

    [ObservableProperty]
    private bool _isSubjectTooLong;

    [ObservableProperty]
    private bool _canCommit;

    [ObservableProperty]
    private string? _commitDisabledReason;

    [ObservableProperty]
    private string _commitButtonText = "Commit (0)";

    [ObservableProperty]
    private string _amendWarning = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContinueEnabled))]
    [NotifyPropertyChangedFor(nameof(ContinueToolTip))]
    private string? _commitBlockedReason;

    // Only "Continue merge" takes the message from the box.
    private bool IsContinueBlocked => AbortOperationName == "merge" && CommitBlockedReason is not null;

    public bool IsContinueEnabled => CanContinueOperation && !IsContinueBlocked;

    public string ContinueToolTip => IsContinueBlocked ? CommitBlockedReason! : ContinueOperationTooltip;

    private StoredMessage? _headMessage;
    private StoredMessage? _pendingMessage;

    partial void OnCommitMessageChanged(string value)
    {
        UpdateSubjectCounter();
        UpdateCommitState();
        _amendAtLastEdit = Amend;
        _draftTimer.Stop();
        _draftTimer.Start();
    }

    private readonly IUiTimer _draftTimer;
    private bool _amendAtLastEdit;

    internal event Action<string>? CommitDraftChanged;

    public void FlushCommitDraft()
    {
        if (!_draftTimer.IsEnabled)
        {
            return;
        }

        _draftTimer.Stop();
        RaiseCommitDraft();
    }

    private void RaiseCommitDraft()
    {
        if (_amendAtLastEdit || CommitMessage == _autoFilledMessage)
        {
            return;
        }

        CommitDraftChanged?.Invoke(CommitMessage);
    }

    partial void OnSubjectLimitChanged(int value) => UpdateSubjectCounter();

    private void UpdateSubjectCounter()
    {
        var subject = CommitMessage.Split('\n')[0].TrimEnd('\r');
        SubjectLengthText = $"{subject.Length}/{SubjectLimit}";
        IsSubjectTooLong = subject.Length > SubjectLimit;
    }

    partial void OnAmendChanged(bool value)
    {
        CancelAndDispose(ref _amendCancellation);
        _amendCheck = null;
        if (value)
        {
            _headMessage = null;
            _amendCancellation = new CancellationTokenSource();
            _ui.Observe(LoadAmendInfoAsync(_amendCancellation.Token), "Load amend info");
        }
        else
        {
            AmendWarning = string.Empty;
        }

        UpdateCommitState();
    }

    private AmendCheck? _amendCheck;
    private string? _autoFilledMessage;
    private string? _offeredPendingMessage;

    /// <summary>
    /// Shows the message that git prepared for a merge or a squash in the commit box.
    /// The box is changed only when it is empty or still holds the text that this method put there.
    /// Each prepared message is offered once, so a box that the user cleared stays empty.
    /// </summary>
    private async Task FillPendingMessageAsync(CancellationToken cancellationToken)
    {
        string? pending;
        try
        {
            pending = await MergeOps.ReadPendingMessageAsync(Session.GitDir, cancellationToken);
        }
        catch (IOException)
        {
            return;
        }

        var stored = pending is not null && pending.Contains('\uFFFD')
            ? await new StoredMessageReader(Session.Runner).ReadPendingAsync(RepoPath, Session.GitDir, cancellationToken)
            : null;
        await _ui.InvokeAsync(() =>
        {
            _pendingMessage = stored;
            UpdateCommitState();
            if (pending is not null && pending == _offeredPendingMessage)
            {
                return;
            }

            _offeredPendingMessage = pending;
            var untouched = string.IsNullOrWhiteSpace(CommitMessage) || CommitMessage == _autoFilledMessage;
            if (!untouched)
            {
                _autoFilledMessage = null;
                return;
            }

            CommitMessage = pending ?? string.Empty;
            _autoFilledMessage = pending;
        });
    }

    private async Task LoadAmendInfoAsync(CancellationToken cancellationToken)
    {
        try
        {
            _headMessage = await new StoredMessageReader(Session.Runner).ReadAsync(RepoPath, "HEAD", cancellationToken);
            if (!string.IsNullOrWhiteSpace(_headMessage.Text) && string.IsNullOrWhiteSpace(CommitMessage))
            {
                CommitMessage = _headMessage.Text;
            }

            UpdateCommitState();
            var check = await ReadAmendCheckAsync(cancellationToken);
            _amendCheck = check;
            AmendWarning = check.Warning;
        }
        catch (GitException)
        {
        }
    }

    private async Task<AmendCheck> ReadAmendCheckAsync(CancellationToken cancellationToken) => new(
        (await Session.ReadHeadAsync(cancellationToken)).Sha,
        await new CommitOps(Session.Runner).TryIsHeadOnRemoteAsync(RepoPath, cancellationToken));

    // The user can push or commit in another program after the box showed its warning.
    private async Task ThrowIfAmendChangedAsync(CancellationToken cancellationToken)
    {
        if (AmendCheck.StopReason(_amendCheck, await ReadAmendCheckAsync(cancellationToken)) is not { } reason)
        {
            return;
        }

        if (_headMessage is { } old && CommitMessageRules.IsUnchanged(old, CommitMessage))
        {
            CommitMessage = string.Empty;
        }

        await LoadAmendInfoAsync(cancellationToken);
        throw new InvalidOperationException(reason);
    }

    private void UpdateCommitState()
    {
        CommitButtonText = Amend
            ? StagedChanges.Count > 0 ? "Amend" : "Amend message"
            : $"Commit ({StagedChanges.Count})";
        var stored = Amend ? _headMessage : _pendingMessage ?? CopiedHeadMessage();
        CommitBlockedReason = CommitMessageRules.BlockedReason(stored, CommitMessage);
        var disabledReason = DisabledActionRules.CommitBlockedReason(StagedChanges.Count > 0, Amend, CommitMessage, CommitBlockedReason);
        CanCommit = disabledReason is null;
        CommitDisabledReason = disabledReason;
    }

    // The box can still hold the message that Amend filled in. Git cannot reuse it for a new commit.
    private StoredMessage? CopiedHeadMessage() =>
        _headMessage is { } head && CommitMessageRules.IsUnchanged(head, CommitMessage)
            ? head with { IsCopy = true }
            : null;

    internal event Action<string>? CommitSucceeded;

    public Task<string?> CommitAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(async token =>
        {
            var message = CommitMessage;
            var amend = Amend;
            var noVerify = BypassHooks;
            var signOff = SignOff;
            if (amend)
            {
                await ThrowIfAmendChangedAsync(token);
            }

            await new CommitOps(Session.Runner).CommitAsync(RepoPath, message, amend, onOutput, noVerify, signOff, cancellationToken: token);
            await _ui.InvokeAsync(() =>
            {
                CommitMessage = string.Empty;
                _draftTimer.Stop();
                Amend = false;
                _headMessage = null;
                BypassHooks = false;
                SignOff = false;
                AmendWarning = string.Empty;
                SelectedChange = null;
                CommitSucceeded?.Invoke(message);
            });
        }, cancellationToken);

    private DiffFile? _workingDiffFile;
    private FileChangeItem? _workingChange;
    private IReadOnlyList<FileChangeItem> _selectedChanges = [];
    private bool _suppressSelectedChangeLoad;

    public IReadOnlyList<FileChangeItem> SelectedChanges => _selectedChanges;

    public void SetSelectedChanges(IReadOnlyList<FileChangeItem> changes, FileChangeItem? selected)
    {
        var ordered = changes
            .OrderByDescending(change => change.IsStaged)
            .ToList();
        if (ordered.Count == _selectedChanges.Count
            && ordered.SequenceEqual(_selectedChanges)
            && Equals(SelectedChange, selected))
        {
            return;
        }

        _selectedChanges = ordered;
        UpdateSelectionSummary();
        if (!Equals(SelectedChange, selected))
        {
            _suppressSelectedChangeLoad = true;
            try
            {
                SelectedChange = selected;
            }
            finally
            {
                _suppressSelectedChangeLoad = false;
            }
        }

        _ui.Observe(LoadWorkingDiffSelectionAsync(ordered), "Load working diff");
    }

    partial void OnSelectedChangeChanged(FileChangeItem? value)
    {
        if (_suppressSelectedChangeLoad)
        {
            return;
        }

        _selectedChanges = value is null ? [] : [value];
        if (value is null)
        {
            _changeTrees.ClearSelection();
        }

        UpdateSelectionSummary();
        _ui.Observe(LoadWorkingDiffSelectionAsync(_selectedChanges), "Load working diff");
    }

    public Task<string?> StageFilesAsync(IReadOnlyList<string> paths, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).StageAsync(RepoPath, paths, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> UnstageFilesAsync(IReadOnlyList<string> paths, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).UnstageAsync(RepoPath, paths, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> DiscardChangesAsync(
        DiscardSelection selection,
        IReadOnlyDictionary<string, FileStamp?> shown,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(
            token => Task.Run(
                () => new DiscardOps(Session, _platformShell).DiscardAsync(
                    selection.Tracked, selection.UntrackedFiles, selection.UntrackedFolders, selection.IntentToAdd, shown, onOutput, cancellationToken: token),
                token),
            cancellationToken);

    private string ToFullPath(string relativePath) =>
        Path.Combine(
            RepoPath,
            relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    /// <summary>The new files that <see cref="DiscardAllChangesAsync"/> moves to the bin. Read them before the question.</summary>
    public Task<IReadOnlyList<string>> ReadNewFilesAsync(IReadOnlyList<string> paths) =>
        Task.Run(() => new DiscardOps(Session, _platformShell).ReadNewFilesAsync(paths));

    /// <summary>What the discard question shows, with the new files that go to the bin. Read it before the question.</summary>
    public Task<IReadOnlyDictionary<string, FileStamp?>> ReadStampsAsync(DiscardSelection selection, IEnumerable<FileChangeItem> items) =>
        ReadStampsAsync([.. selection.Tracked, .. selection.UntrackedFiles], items);

    /// <summary>What the discard question shows. Read it before the question.</summary>
    public Task<IReadOnlyDictionary<string, FileStamp?>> ReadStampsAsync(IReadOnlyList<string> paths, IEnumerable<FileChangeItem> items)
    {
        var shownDeleted = DiscardTargets.ShownDeleted(items);
        return Task.Run(() => new DiscardOps(Session, _platformShell).ReadStamps(paths, shownDeleted));
    }

    public Task<string?> DiscardAllChangesAsync(
        IReadOnlyList<string> paths,
        IReadOnlyList<string> newFiles,
        IReadOnlyDictionary<string, FileStamp?> shown,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(
            token => Task.Run(() => new DiscardOps(Session, _platformShell).DiscardAllAsync(paths, newFiles, shown, onOutput, token), token),
            cancellationToken);

    /// <summary>The diff on the screen now. Take it before a question to the user, and pass it to the operation.</summary>
    public ShownDiff? CaptureShownDiff() =>
        _workingChange is { } change && _workingDiffFile is { } file
            ? new ShownDiff(change, file, GetSelectedWorkingDiffGroups())
            : null;

    /// <returns>False when the file changed and nothing was discarded.</returns>
    public Task<bool> DiscardHunkAsync(ShownDiff shown, int hunkIndex, CancellationToken cancellationToken = default) =>
        DiscardShownAsync(shown, () => [PatchBuilder.WholeHunk(shown.File, hunkIndex)], cancellationToken);

    /// <returns>False when the file changed and nothing was discarded.</returns>
    public Task<bool> DiscardSelectedLinesAsync(ShownDiff shown, CancellationToken cancellationToken = default) =>
        DiscardShownAsync(shown, () => shown.SelectedLines, cancellationToken);

    private Task<bool> DiscardShownAsync(
        ShownDiff shown,
        Func<IReadOnlyList<(int HunkIndex, IReadOnlySet<int> LineIndexes)>> groups,
        CancellationToken cancellationToken)
    {
        if (shown.Change.IsStaged)
        {
            throw new InvalidOperationException("Select an unstaged file to discard changes.");
        }

        return ApplyShownAsync(
            shown,
            token => new PartialChangeOps(Session.Runner).DiscardAsync(RepoPath, shown.File, groups(), cancellationToken: token),
            cancellationToken);
    }

    private async Task<bool> ApplyShownAsync(ShownDiff shown, Func<CancellationToken, Task<bool>> apply, CancellationToken cancellationToken)
    {
        // The buttons are off then. An option can also change after the caller took the diff.
        if (_diffWhitespace != DiffWhitespace.Exact || shown.File.IgnoresWhitespace)
        {
            throw new InvalidOperationException(PartialChangeOps.HiddenChangesReason);
        }

        var done = false;
        await ExecuteIndexOperationAsync(async token =>
        {
            done = Equals(_workingChange, shown.Change)
                && _workingDiffFile?.HasSameContent(shown.File) == true
                && await apply(token);
            _reloadWorkingDiffAfterStatus = true;
        }, cancellationToken);
        return done;
    }

    public Task<string?> StageAllAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).StageAllAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> UnstageAllAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).UnstageAllAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);

    /// <returns>False when the file changed and nothing was staged or unstaged.</returns>
    public Task<bool> ApplyHunkAsync(ShownDiff shown, int hunkIndex, CancellationToken cancellationToken = default) =>
        ApplyShownToIndexAsync(shown, () => [PatchBuilder.WholeHunk(shown.File, hunkIndex)], cancellationToken);

    /// <returns>False when the file changed and nothing was staged or unstaged.</returns>
    public Task<bool> ApplySelectedLinesAsync(ShownDiff shown, CancellationToken cancellationToken = default) =>
        ApplyShownToIndexAsync(shown, () => shown.SelectedLines, cancellationToken);

    private Task<bool> ApplyShownToIndexAsync(
        ShownDiff shown,
        Func<IReadOnlyList<(int HunkIndex, IReadOnlySet<int> LineIndexes)>> groups,
        CancellationToken cancellationToken) =>
        ApplyShownAsync(
            shown,
            token => new PartialChangeOps(Session.Runner).ApplyToIndexAsync(
                RepoPath, shown.File, groups(), shown.Change.IsStaged, cancellationToken: token),
            cancellationToken);

    private async Task<string?> ExecuteIndexOperationAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        RepoStatus? before = null;
        await RunMutatingAsync(
            token =>
            {
                before = _lastStatus;
                return action(token);
            },
            RefreshStatusAfterCommandAsync,
            cancellationToken);

        // The submodules refresh outside the queue, so the next command does not wait for "git submodule status".
        if (RefreshParts.AfterIndexCommand(before, _lastStatus) is var parts and not RepoChangeKind.None)
        {
            _ui.Observe(RefreshForChangeAsync(parts), "Refresh submodules");
        }

        return null;
    }

    private static char StatusLetter(FileChangeStatus status) => status switch
    {
        FileChangeStatus.Added => 'A',
        FileChangeStatus.Deleted => 'D',
        FileChangeStatus.Renamed => 'R',
        FileChangeStatus.Copied => 'C',
        FileChangeStatus.TypeChanged => 'T',
        FileChangeStatus.Unmerged => 'U',
        FileChangeStatus.Untracked => '?',
        _ => 'M',
    };
}
