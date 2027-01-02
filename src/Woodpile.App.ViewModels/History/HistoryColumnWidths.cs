using CommunityToolkit.Mvvm.ComponentModel;

namespace Woodpile.App.ViewModels;

public partial class HistoryColumnWidths : ObservableObject
{
    [ObservableProperty]
    private double _graphWidth = 120;

    [ObservableProperty]
    private double _authorWidth = 180;

    [ObservableProperty]
    private double _dateWidth = 140;

    [ObservableProperty]
    private double _commitWidth = 80;
}
