using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Woodpile.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    [ObservableProperty]
    private RepoTabViewModel? _activeTab;

    [ObservableProperty]
    private bool _hasActiveTab;

    [ObservableProperty]
    private bool _isEmpty = true;

    public ObservableCollection<RepoTabViewModel> Tabs { get; } = [];

    [RelayCommand]
    private void OpenRepository()
    {
        var tab = new RepoTabViewModel("Sample repository");
        Tabs.Add(tab);
        ActiveTab = tab;
        UpdateState();
    }

    [RelayCommand]
    private void CloseActiveTab()
    {
        if (ActiveTab is not { } tab)
        {
            return;
        }

        Tabs.Remove(tab);
        ActiveTab = Tabs.Count > 0 ? Tabs[0] : null;
        UpdateState();
    }

    private void UpdateState()
    {
        HasActiveTab = ActiveTab is not null;
        IsEmpty = Tabs.Count == 0;
    }
}
