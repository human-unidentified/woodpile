using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Woodpile.App.ViewModels;

public partial class HistoryColumnWidths : ObservableObject
{
    [ObservableProperty]
    private GridLength _graphWidth = new(120);

    [ObservableProperty]
    private GridLength _authorWidth = new(180);

    [ObservableProperty]
    private GridLength _dateWidth = new(140);

    [ObservableProperty]
    private GridLength _commitWidth = new(80);
}
