using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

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
    private bool _canContinueOperation;

    [ObservableProperty]
    private bool _canSkipOperation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SkipOperationTooltip))]
    private string _skipOperationName = "revert";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AbortOperationText))]
    [NotifyPropertyChangedFor(nameof(AbortOperationTooltip))]
    private string _abortOperationName = "merge";

    public string AbortOperationText => $"Abort {AbortOperationName}";

    public string AbortOperationTooltip => $"Cancel the {AbortOperationName} and return to the state before it (git {AbortOperationName} --abort)";

    public string SkipOperationTooltip => $"Drop this {SkipOperationName} and keep the branch as it is (git {SkipOperationName} --skip)";

    [ObservableProperty]
    private string _operationBannerText = string.Empty;
}
