using CommunityToolkit.Mvvm.ComponentModel;

namespace Woodpile.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    [ObservableProperty]
    private string _status = "20,000 lines | virtualized rendering | read-only";

    public IReadOnlyList<DiffSampleLine> Lines { get; } = DiffSampleData.Create(20_000);
}
