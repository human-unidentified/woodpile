using Avalonia.Controls;

namespace Woodpile.App.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Opened += (_, _) => Title = $"Woodpile — {Program.StartupWatch.ElapsedMilliseconds} ms";
    }
}
