using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Platform.Logging;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;

namespace Woodpile.App;

public sealed partial class App : Application
{
    public const string AccentBrushKey = "WoodpileAccentBrush";
    public const string AccentForegroundBrushKey = "WoodpileAccentForegroundBrush";
    public const string AccentTextBrushKey = "WoodpileAccentTextBrush";

    private FileLog? _fileLog;
    private readonly IPlatformShell _platformShell = new PlatformShell();
    private bool _showingCrashDialog;
    private string _accentOverride = "System";
    private Color? _accentColor;

    public event Action? FontSettingsChanged;

    public void NotifyFontSettingsChanged() => FontSettingsChanged?.Invoke();

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var paths = AppPaths.ForCurrentProcess();
        _fileLog = new FileLog(paths.LogsDirectory);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
            {
                _fileLog?.Error("app", exception);
            }
            else
            {
                _fileLog?.Error("app", e.ExceptionObject?.ToString() ?? "Unknown error");
            }
        };
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            _fileLog?.Error("ui", e.Exception);
            e.Handled = true;
            ScheduleCrashDialog(e.Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _fileLog?.Error("task", e.Exception);
            e.SetObserved();
        };

        if (PlatformSettings is { } platformSettings)
        {
            ApplyAccent(platformSettings.GetColorValues());
            platformSettings.ColorValuesChanged += OnColorValuesChanged;
        }

        ActualThemeVariantChanged += (_, _) =>
        {
            if (_accentColor is { } accent)
            {
                ApplyAccentColor(accent);
            }
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var askPassServer = StartAskPassServer(desktop);
            desktop.Exit += (_, _) => askPassServer?.Dispose();
            var viewModel = new MainWindowViewModel(
                new SettingsStore(paths.SettingsPath),
                _fileLog,
                _platformShell,
                askPassServer?.AskPass);
            viewModel.LoadPreferences();
            desktop.MainWindow = new MainWindow(viewModel);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private AskPassServer? StartAskPassServer(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (Environment.ProcessPath is not { } helperPath)
        {
            return null;
        }

        try
        {
            return new AskPassServer(
                helperPath,
                (question, token) => AskPassDialogs.ShowAsync(desktop.MainWindow, question, token));
        }
        // ArgumentException: on Linux and macOS a long temporary folder makes the socket path too long.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _fileLog?.Error("app", exception);
            return null;
        }
    }

    internal static void FireAndForget(Task task, string context)
    {
        _ = ObserveAsync(task, context);

        static async Task ObserveAsync(Task task, string context)
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                (Application.Current as App)?.LogCritical(context, exception);
            }
        }
    }

    private void ScheduleCrashDialog(Exception exception)
    {
        Dispatcher.UIThread.Post(() => FireAndForget(ShowCrashDialogAsync(exception), "Crash dialog"));
    }

    private async Task ShowCrashDialogAsync(Exception exception)
    {
        if (_showingCrashDialog
            || ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop
            || desktop.MainWindow is not { IsVisible: true } owner)
        {
            return;
        }

        _showingCrashDialog = true;
        try
        {
            var dialog = new CrashDialog(
                exception.Message,
                _fileLog?.CurrentLogPath ?? string.Empty,
                _platformShell);
            await dialog.ShowDialog(owner);
        }
        catch (Exception dialogException)
        {
            _fileLog?.Error("ui", dialogException);
        }
        finally
        {
            _showingCrashDialog = false;
        }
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
        _fileLog?.Error("app", $"{context}: {exception}");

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
        _accentColor = accent;
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var source = new Rgb(accent.R, accent.G, accent.B);
        var fill = AccentColors.FillColor(source, dark, ThemeColors(AccentColors.FillBackgroundKeys));
        var text = AccentColors.TextColor(source, dark, ThemeColors(AccentColors.TextBackgroundKeys));
        Resources[AccentBrushKey] = new SolidColorBrush(ToColor(fill, accent.A));
        Resources[AccentForegroundBrushKey] = new SolidColorBrush(ToColor(AccentColors.ForegroundOn(fill), accent.A));
        Resources[AccentTextBrushKey] = new SolidColorBrush(ToColor(text, accent.A));
    }

    private List<Rgb> ThemeColors(IReadOnlyList<string> keys)
    {
        var colors = new List<Rgb>(keys.Count);
        foreach (var key in keys)
        {
            if (this.TryFindResource(key, ActualThemeVariant, out var value) && value is ISolidColorBrush brush)
            {
                colors.Add(new Rgb(brush.Color.R, brush.Color.G, brush.Color.B));
            }
        }

        return colors;
    }

    private static Color ToColor(Rgb rgb, byte alpha) => Color.FromArgb(alpha, rgb.R, rgb.G, rgb.B);
}
