using System.Collections.ObjectModel;
using Avalonia.Threading;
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

    public string CleanPlaceholderSubtitle => HasAhead
        ? Ahead == 1 ? "1 commit to push." : $"{Ahead} commits to push."
        : "The working copy is clean.";

    [ObservableProperty]
    private string _stagedHeader = "STAGED";

    [ObservableProperty]
    private string _unstagedHeader = "UNSTAGED";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedChange))]
    [NotifyPropertyChangedFor(nameof(SelectedChangeActionLabel))]
    private FileChangeItem? _selectedChange;

    public bool HasSelectedChange => SelectedChange is not null;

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
            App.FireAndForget(LoadCommitIdentityAsync(), "Load commit identity");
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
    private string _commitButtonText = "Commit (0)";

    [ObservableProperty]
    private string _amendWarning = string.Empty;

    partial void OnCommitMessageChanged(string value)
    {
        UpdateSubjectCounter();
        UpdateCommitState();
        _amendAtLastEdit = Amend;
        _draftTimer.Stop();
        _draftTimer.Start();
    }

    private readonly DispatcherTimer _draftTimer;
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
        if (value)
        {
            App.FireAndForget(LoadAmendInfoAsync(), "Load amend info");
        }
        else
        {
            AmendWarning = string.Empty;
        }

        UpdateCommitState();
    }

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

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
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

    private async Task LoadAmendInfoAsync()
    {
        try
        {
            var operations = new CommitOps(Session.Runner);
            var message = await operations.ReadLastCommitMessageAsync(RepoPath);
            if (!string.IsNullOrWhiteSpace(message) && string.IsNullOrWhiteSpace(CommitMessage))
            {
                CommitMessage = message;
            }

            AmendWarning = await operations.IsHeadOnRemoteAsync(RepoPath)
                ? "Warning: the last commit is already on a remote."
                : string.Empty;
        }
        catch (GitException)
        {
        }
    }

    private void UpdateCommitState()
    {
        CommitButtonText = Amend
            ? StagedChanges.Count > 0 ? "Amend" : "Amend message"
            : $"Commit ({StagedChanges.Count})";
        CanCommit = (StagedChanges.Count > 0 || Amend) && !string.IsNullOrWhiteSpace(CommitMessage);
    }

    internal event Action<string>? CommitSucceeded;

    public Task<string?> CommitAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(async token =>
        {
            var message = CommitMessage;
            var amend = Amend;
            var noVerify = BypassHooks;
            var signOff = SignOff;
            await new CommitOps(Session.Runner).CommitAsync(RepoPath, message, amend, onOutput, noVerify, signOff, cancellationToken: token);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                CommitMessage = string.Empty;
                _draftTimer.Stop();
                Amend = false;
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

        App.FireAndForget(LoadWorkingDiffSelectionAsync(ordered), "Load working diff");
    }

    partial void OnSelectedChangeChanged(FileChangeItem? value)
    {
        if (_suppressSelectedChangeLoad)
        {
            return;
        }

        _selectedChanges = value is null ? [] : [value];
        App.FireAndForget(LoadWorkingDiffSelectionAsync(_selectedChanges), "Load working diff");
    }

    public Task<string?> StageFilesAsync(IReadOnlyList<string> paths, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).StageAsync(RepoPath, paths, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> UnstageFilesAsync(IReadOnlyList<string> paths, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).UnstageAsync(RepoPath, paths, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> DiscardChangesAsync(IReadOnlyList<FileChangeItem> items, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(async token =>
        {
            if (items.Any(item => item.IsStaged))
            {
                throw new InvalidOperationException("Unstage staged files before discarding them.");
            }

            var tracked = items.Where(item => item.Status != '?').Select(item => item.Path).ToList();
            if (tracked.Count > 0)
            {
                await new IndexOps(Session.Runner).RestoreWorktreeAsync(RepoPath, tracked, onOutput, cancellationToken: token);
                return;
            }

            await Task.Run(async () =>
            {
                foreach (var item in items.Where(item => item.Status == '?'))
                {
                    token.ThrowIfCancellationRequested();
                    var fullPath = ToFullPath(item.Path);
                    if (item.Path.EndsWith('/') || item.Path.EndsWith('\\'))
                    {
                        var files = await Session.ReadUntrackedFilesAsync(item.Path, token);
                        foreach (var file in files)
                        {
                            token.ThrowIfCancellationRequested();
                            _platformShell.DeleteToRecycleBin(ToFullPath(file));
                        }

                        DeleteEmptyDirectories(fullPath);
                    }
                    else
                    {
                        _platformShell.DeleteToRecycleBin(fullPath);
                    }
                }
            }, token);
        }, cancellationToken);

    private string ToFullPath(string relativePath) =>
        Path.Combine(
            RepoPath,
            relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    private static void DeleteEmptyDirectories(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(path))
        {
            DeleteEmptyDirectories(directory);
        }

        if (!Directory.EnumerateFileSystemEntries(path).Any())
        {
            Directory.Delete(path, recursive: false);
        }
    }

    public Task<string?> DiscardAllChangesAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).RestoreAllWorktreeAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> DiscardHunkAsync(int hunkIndex, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        var change = _workingChange;
        var file = _workingDiffFile;
        return ExecuteIndexOperationAsync(async token =>
        {
            if (change is null || file is null)
            {
                return;
            }

            if (!ReferenceEquals(_workingDiffFile, file))
            {
                SearchStatusChanged?.Invoke("Selection changed, operation skipped");
                return;
            }

            if (change.IsStaged)
            {
                throw new InvalidOperationException("Select an unstaged file to discard a hunk.");
            }

            var patch = PatchBuilder.BuildHunk(file, hunkIndex, reverse: false);
            await new IndexOps(Session.Runner).ApplyPatchToWorktreeAsync(RepoPath, patch, reverse: true, onOutput: onOutput, cancellationToken: token);
            _reloadWorkingDiffAfterStatus = true;
        }, cancellationToken);
    }

    public Task<string?> StageAllAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).StageAllAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> UnstageAllAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteIndexOperationAsync(token => new IndexOps(Session.Runner).UnstageAllAsync(RepoPath, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> ApplyHunkAsync(int hunkIndex, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        var change = _workingChange;
        var file = _workingDiffFile;
        return ExecuteIndexOperationAsync(async token =>
        {
            if (change is null || file is null)
            {
                return;
            }

            if (!ReferenceEquals(_workingDiffFile, file))
            {
                SearchStatusChanged?.Invoke("Selection changed, operation skipped");
                return;
            }

            var reverse = change.IsStaged;
            var patch = PatchBuilder.BuildHunk(file, hunkIndex, reverse);
            await new IndexOps(Session.Runner).ApplyPatchToIndexAsync(RepoPath, patch, reverse, onOutput, cancellationToken: token);
            _reloadWorkingDiffAfterStatus = true;
        }, cancellationToken);
    }

    public Task<string?> ApplySelectedLinesAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        var change = _workingChange;
        var file = _workingDiffFile;
        var selectedGroups = GetSelectedWorkingDiffGroups();
        return ExecuteIndexOperationAsync(async token =>
        {
            if (change is null || file is null)
            {
                return;
            }

            if (!ReferenceEquals(_workingDiffFile, file))
            {
                SearchStatusChanged?.Invoke("Selection changed, operation skipped");
                return;
            }

            var reverse = change.IsStaged;
            if (selectedGroups.Count == 0)
            {
                throw new InvalidOperationException("Select at least one changed line.");
            }

            var patch = PatchBuilder.Build(file, selectedGroups, reverse);
            await new IndexOps(Session.Runner).ApplyPatchToIndexAsync(RepoPath, patch, reverse, onOutput, cancellationToken: token);

            _reloadWorkingDiffAfterStatus = true;
        }, cancellationToken);
    }

    public Task<string?> DiscardSelectedLinesAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        var change = _workingChange;
        var file = _workingDiffFile;
        var selectedGroups = GetSelectedWorkingDiffGroups();
        return ExecuteIndexOperationAsync(async token =>
        {
            if (change is null || file is null)
            {
                return;
            }

            if (!ReferenceEquals(_workingDiffFile, file))
            {
                SearchStatusChanged?.Invoke("Selection changed, operation skipped");
                return;
            }

            if (change.IsStaged)
            {
                throw new InvalidOperationException("Select an unstaged file to discard selected lines.");
            }

            if (selectedGroups.Count == 0)
            {
                throw new InvalidOperationException("Select at least one changed line.");
            }

            var patch = PatchBuilder.Build(file, selectedGroups, reverse: true);
            await new IndexOps(Session.Runner).ApplyPatchToWorktreeAsync(RepoPath, patch, reverse: true, onOutput: onOutput, cancellationToken: token);

            _reloadWorkingDiffAfterStatus = true;
        }, cancellationToken);
    }

    private async Task<string?> ExecuteIndexOperationAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        await RunMutatingAsync(async token =>
        {
            await action(token);
            await RefreshInfoAsync(CancellationToken.None);
        }, cancellationToken);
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
