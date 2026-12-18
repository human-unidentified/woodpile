using CommunityToolkit.Mvvm.ComponentModel;

namespace Woodpile.App.ViewModels;

public sealed partial class WorktreeItem : ObservableObject
{
    public WorktreeItem(string path, bool isMain, string name)
    {
        Path = path;
        IsMain = isMain;
        _name = name;
    }

    public string Path { get; }

    public bool IsMain { get; }

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    private string _branchText = string.Empty;

    [ObservableProperty]
    private string _branchName = string.Empty;

    [ObservableProperty]
    private int _changesCount;

    [ObservableProperty]
    private string _changesText = "0 changes";

    [ObservableProperty]
    private bool _isLocked;

    [ObservableProperty]
    private bool _isPrunable;

    [ObservableProperty]
    private bool _isCurrent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAgent))]
    private string _agent = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTask))]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    private string _task = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private string _status = string.Empty;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private string _activityGlyph = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActivityText))]
    private string _activityText = string.Empty;

    public bool HasAgent => !string.IsNullOrEmpty(Agent);

    public string Subtitle => string.IsNullOrEmpty(Task) ? BranchText : $"{BranchText} · {Task}";

    public bool HasTask => !string.IsNullOrEmpty(Task);

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    public bool HasActivityText => !string.IsNullOrEmpty(ActivityText);
}
