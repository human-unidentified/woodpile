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
    private string _operationBannerText = string.Empty;
}
