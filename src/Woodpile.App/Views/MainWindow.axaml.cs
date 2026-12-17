using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;

namespace Woodpile.App.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Opened += (_, _) => Title = $"Woodpile — {Program.StartupWatch.ElapsedMilliseconds} ms";
    }

    private void OnThemeChanged(object? sender, RoutedEventArgs e)
    {
        if (Application.Current is not App app)
        {
            return;
        }

        if (LightThemeButton.IsChecked == true)
        {
            app.SetTheme(ThemeVariant.Light);
        }
        else if (DarkThemeButton.IsChecked == true)
        {
            app.SetTheme(ThemeVariant.Dark);
        }
        else
        {
            app.SetTheme(ThemeVariant.Default);
        }
    }
}
