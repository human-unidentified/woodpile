using System.Collections;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Woodpile.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    [ObservableProperty]
    private string _status = "100,000 rows | 4 lanes | virtualized list";

    public IList Rows { get; } = new GraphPrototypeSource(100_000);
}
