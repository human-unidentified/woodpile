using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Woodpile.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    [ObservableProperty]
    private string _greeting = "Woodpile — git-клиент для работы с репозиториями.";

    [ObservableProperty]
    private string _buttonStatus = "Кнопка ещё не нажата.";

    [RelayCommand]
    private void Click() => ButtonStatus = "Кнопка работает.";
}
