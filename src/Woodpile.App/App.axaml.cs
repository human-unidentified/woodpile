using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;

namespace Woodpile.App;

public sealed partial class App : Application
{
    public const string AccentBrushKey = "WoodpileAccentBrush";
    public const string AccentForegroundBrushKey = "WoodpileAccentForegroundBrush";

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (PlatformSettings is { } platformSettings)
        {
            ApplyAccent(platformSettings.GetColorValues());
            platformSettings.ColorValuesChanged += OnColorValuesChanged;
        }

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var viewModel = new MainWindowViewModel();
            viewModel.LoadPreferences();
            desktop.MainWindow = new MainWindow(viewModel);
        }

        base.OnFrameworkInitializationCompleted();
    }

    public void SetTheme(ThemeVariant variant)
    {
        RequestedThemeVariant = variant;
    }

    private void OnColorValuesChanged(object? sender, PlatformColorValues e) => ApplyAccent(e);

    private void ApplyAccent(PlatformColorValues colors)
    {
        var accent = colors.AccentColor1;
        var luminance = (0.299 * accent.R) + (0.587 * accent.G) + (0.114 * accent.B);

        Resources[AccentBrushKey] = new SolidColorBrush(accent);
        Resources[AccentForegroundBrushKey] = new SolidColorBrush(luminance > 140 ? Colors.Black : Colors.White);
    }
}
