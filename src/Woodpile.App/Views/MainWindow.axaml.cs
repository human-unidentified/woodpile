using Avalonia.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Opened += async (_, _) =>
        {
            Title = $"Woodpile — {Program.StartupWatch.ElapsedMilliseconds} ms";
            if (DataContext is MainWindowViewModel viewModel)
            {
                await viewModel.LoadAsync();
            }
        };
    }
}
