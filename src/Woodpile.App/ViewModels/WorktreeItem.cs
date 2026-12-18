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
    private string _branchText = string.Empty;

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
}
