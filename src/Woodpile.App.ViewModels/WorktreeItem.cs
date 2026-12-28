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
    [NotifyPropertyChangedFor(nameof(Tooltip))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    [NotifyPropertyChangedFor(nameof(Tooltip))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private string _branchText = string.Empty;

    [ObservableProperty]
    private string _branchName = string.Empty;

    [ObservableProperty]
    private int _changesCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tooltip))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private string _changesText = "0 changes";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tooltip))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private bool _isLocked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tooltip))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private bool _isPrunable;

    [ObservableProperty]
    private bool _isCurrent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAgent))]
    private string _agent = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTask))]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    [NotifyPropertyChangedFor(nameof(Tooltip))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private string _task = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private string _status = string.Empty;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActivityText))]
    [NotifyPropertyChangedFor(nameof(Tooltip))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private string _activityText = string.Empty;

    public bool HasAgent => !string.IsNullOrEmpty(Agent);

    public string Subtitle => string.IsNullOrEmpty(Task) ? BranchText : $"{BranchText} · {Task}";

    public bool HasTask => !string.IsNullOrEmpty(Task);

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    public bool HasActivityText => !string.IsNullOrEmpty(ActivityText);

    public string Tooltip => SidebarHints.WorktreeTooltip(this);

    public string AccessibleName => SidebarHints.WorktreeAccessibleName(this);
}
