using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Core.Infra;

namespace Woodpile.App;

public sealed partial class App : Application
{
    public const string AccentBrushKey = "WoodpileAccentBrush";
    public const string AccentForegroundBrushKey = "WoodpileAccentForegroundBrush";

    private AppLog? _criticalLog;
    private string _accentOverride = "System";

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        _criticalLog = new AppLog(AppPaths.ForCurrentProcess().LogsDirectory);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
            {
                _criticalLog?.WriteCritical("UnhandledException", exception);
            }
            else
            {
                _criticalLog?.WriteCritical("UnhandledException", e.ExceptionObject?.ToString() ?? "Unknown error");
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _criticalLog?.WriteCritical("UnobservedTaskException", e.Exception);
            e.SetObserved();
        };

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

    public void SetAccentOverride(string? accent)
    {
        var value = accent?.Trim() ?? string.Empty;
        if (value.Length == 0 || string.Equals(value, "System", StringComparison.OrdinalIgnoreCase))
        {
            _accentOverride = "System";
        }
        else if (Color.TryParse(value, out var parsed))
        {
            _accentOverride = $"#{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}";
        }
        else
        {
            _accentOverride = "System";
        }

        if (_accentOverride != "System" && Color.TryParse(_accentOverride, out var custom))
        {
            ApplyAccentColor(custom);
        }
        else if (PlatformSettings is { } platformSettings)
        {
            ApplyAccentColor(platformSettings.GetColorValues().AccentColor1);
        }
    }

    public void LogCritical(string context, Exception exception) =>
        _criticalLog?.WriteCritical(context, exception);

    private void OnColorValuesChanged(object? sender, PlatformColorValues e) => ApplyAccent(e);

    private void ApplyAccent(PlatformColorValues colors)
    {
        if (_accentOverride != "System" && Color.TryParse(_accentOverride, out var custom))
        {
            ApplyAccentColor(custom);
            return;
        }

        ApplyAccentColor(colors.AccentColor1);
    }

    private void ApplyAccentColor(Color accent)
    {
        var luminance = (0.299 * accent.R) + (0.587 * accent.G) + (0.114 * accent.B);
        Resources[AccentBrushKey] = new SolidColorBrush(accent);
        Resources[AccentForegroundBrushKey] = new SolidColorBrush(luminance > 140 ? Colors.Black : Colors.White);
    }
}
