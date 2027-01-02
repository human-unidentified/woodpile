using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    [ObservableProperty]
    private ObservableCollection<ConflictFileItem> _conflictFiles = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChangesPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ShowChangesLists))]
    private bool _hasOperationBanner;

    [ObservableProperty]
    private bool _hasConflicts;

    [ObservableProperty]
    private bool _hasConflictRows;

    [ObservableProperty]
    private bool _allConflictsResolved;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContinueEnabled))]
    private bool _canContinueOperation;

    [ObservableProperty]
    private bool _canSkipOperation;

    [ObservableProperty]
    private bool _canFinishOperation;

    [ObservableProperty]
    private bool _canAbortOperation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SkipOperationTooltip))]
    [NotifyPropertyChangedFor(nameof(SkipOperationNoun))]
    [NotifyPropertyChangedFor(nameof(SkipOperationText))]
    private string _skipOperationName = "revert";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AbortOperationText))]
    [NotifyPropertyChangedFor(nameof(AbortOperationTooltip))]
    [NotifyPropertyChangedFor(nameof(ContinueOperationText))]
    [NotifyPropertyChangedFor(nameof(IsContinueEnabled))]
    [NotifyPropertyChangedFor(nameof(ContinueToolTip))]
    private string _abortOperationName = "merge";

    public string AbortOperationText => $"Abort {AbortOperationName}";

    public string AbortOperationTooltip => $"Cancel the {AbortOperationName} and return to the state before it (git {AbortOperationName} --abort)";

    public string SkipOperationNoun => ShownOperation.State switch
    {
        RepoState.Rebasing => "commit",
        RepoState.ApplyingPatches => "patch",
        _ => SkipOperationName,
    };

    public string SkipOperationTooltip => ShownOperation.State is RepoState.Rebasing or RepoState.ApplyingPatches
        ? $"Drop this {SkipOperationNoun} and go on with the next one (git {SkipOperationName} --skip)"
        : $"Drop this {SkipOperationName} and keep the branch as it is (git {SkipOperationName} --skip)";

    [ObservableProperty]
    private string _operationVerb = string.Empty;

    [ObservableProperty]
    private string _operationSubject = string.Empty;

    [ObservableProperty]
    private string _operationConnector = string.Empty;

    [ObservableProperty]
    private string _operationTarget = string.Empty;

    [ObservableProperty]
    private string _operationTitleText = string.Empty;

    [ObservableProperty]
    private string _operationCountText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContinueToolTip))]
    private string _continueOperationTooltip = string.Empty;

    public string ContinueOperationText => $"Continue {AbortOperationName}";

    public string SkipOperationText => $"Skip {SkipOperationNoun}";

    /// <summary>The operation in the banner now. Take it before a question to the user, and pass it to the action.</summary>
    public OperationIdentity ShownOperation => _lastStatus?.OperationIdentity ?? new OperationIdentity(RepoState.Clean, string.Empty);

    /// <summary>Runs the action only when the repository still has the operation that the user saw.</summary>
    private Task<string?> RunOnOperationAsync(OperationIdentity shown, Func<CancellationToken, Task> action, CancellationToken cancellationToken) =>
        ExecuteAndRefreshAsync(async token =>
        {
            await new OperationIdentityReader(Session.Runner).ThrowIfChangedAsync(RepoPath, Session.GitDir, shown, token);
            await action(token);
        }, cancellationToken);

    private string _conflictSessionKey = string.Empty;
    private readonly List<string> _sessionConflictPaths = [];

    private List<ConflictFileItem> BuildConflictRows(RepoStatus status, IReadOnlyList<string> unmergedPaths)
    {
        var key = OperationBannerFormatter.SessionKey(status.State, status.Operation);
        if (status.State == RepoState.Clean || key != _conflictSessionKey)
        {
            _conflictSessionKey = key;
            _sessionConflictPaths.Clear();
        }

        foreach (var path in unmergedPaths)
        {
            if (!_sessionConflictPaths.Contains(path))
            {
                _sessionConflictPaths.Add(path);
            }
        }

        var labels = OperationBannerFormatter.SideLabels(status.State, status.Operation, status.Branch);
        return _sessionConflictPaths
            .Select(path => new ConflictFileItem(path, !unmergedPaths.Contains(path), labels.Ours, labels.Theirs))
            .ToList();
    }

    private void ApplyOperationBanner(RepoStatus status, int remaining)
    {
        var total = ConflictFiles.Count;
        HasConflicts = remaining > 0;
        HasConflictRows = total > 0;
        HasOperationBanner = status.State != RepoState.Clean || HasConflicts;
        AllConflictsResolved = remaining == 0 && total > 0;
        CanContinueOperation = status.State != RepoState.Clean && !HasConflicts;
        CanFinishOperation = OperationBannerFormatter.CanFinish(status.State);
        // A squash merge has no MERGE_HEAD. MergeOps.AbortAsync recognizes it by this file.
        CanAbortOperation = CanFinishOperation
            || (status.State == RepoState.Clean && HasConflicts && File.Exists(Path.Combine(Session.GitDir, "SQUASH_MSG")));
        CanSkipOperation = status.State is RepoState.Reverting or RepoState.CherryPicking or RepoState.Rebasing or RepoState.ApplyingPatches;
        SkipOperationName = status.State switch
        {
            RepoState.CherryPicking => "cherry-pick",
            RepoState.Rebasing => "rebase",
            RepoState.ApplyingPatches => "am",
            _ => "revert",
        };
        AbortOperationName = status.State switch
        {
            RepoState.Rebasing => "rebase",
            RepoState.ApplyingPatches => "am",
            RepoState.CherryPicking => "cherry-pick",
            RepoState.Reverting => "revert",
            _ => "merge",
        };

        var title = OperationBannerFormatter.Title(status.State, status.Operation, status.Branch);
        OperationVerb = title.Verb;
        OperationSubject = title.Subject;
        OperationConnector = title.Connector.Length == 0 ? string.Empty : $" {title.Connector} ";
        OperationTarget = title.Target;
        OperationTitleText = title.Text;
        OperationCountText = OperationBannerFormatter.CountText(status.State, status.Operation, remaining, total);
        ContinueOperationTooltip = OperationBannerFormatter.ContinueTooltip(AbortOperationName, remaining);
    }
}
