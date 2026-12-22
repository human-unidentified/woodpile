using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Woodpile.App.ViewModels;
using Woodpile.Git.Running;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private void OnMenuThemeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string theme } && DataContext is MainWindowViewModel viewModel)
        {
            SwitchTheme(viewModel, theme);
        }
    }

    private void SwitchTheme(MainWindowViewModel viewModel, string theme)
    {
        viewModel.SetTheme(theme);
        ApplyTheme(viewModel.Theme);
    }

    private static void ApplyTheme(string theme)
    {
        if (Application.Current is App app)
        {
            app.SetTheme(theme switch
            {
                "Light" => ThemeVariant.Light,
                "Dark" => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            });
        }
    }

    private static void ApplyAccent(string accent)
    {
        if (Application.Current is App app)
        {
            app.SetAccentOverride(accent);
        }
    }

    private void ApplyFontSettings(MainWindowViewModel viewModel)
    {
        var font = viewModel.UiFontSelection;
        FontFamily = string.IsNullOrWhiteSpace(font.Family)
            ? FontFamily.Default
            : new FontFamily(font.Family);
        FontStyle = FontStyle.Normal;
        FontWeight = font.Weight;
        FontStretch = FontStretch.Normal;
        var scale = Math.Clamp(font.Size, 8, 32) / 12.0;
        FontSize = 14.0 * scale;
        if (Application.Current is { } app)
        {
            app.Resources["UiFontFamily"] = FontFamily;
            app.Resources["UiFontWeight"] = font.Weight;
            foreach (var size in new[] { 9, 10, 11, 12, 13, 14, 15, 16, 24 })
            {
                app.Resources[$"UiFont{size}"] = Math.Round(size * scale, 2);
            }

            app.Resources["HistoryRowHeight"] = Math.Round(HistoryRowBaseHeight * scale, 2);
            app.Resources["HistoryRowCompactHeight"] = Math.Round(HistoryRowCompactBaseHeight * scale, 2);
            if (app is App woodpileApp)
            {
                woodpileApp.NotifyFontSettingsChanged();
            }
        }
    }

    private async void OnOptimizeRepositoryClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var error = await RunProgressCommandAsync(
                tab,
                "Optimizing repository",
                (output, token) => tab.OptimizeRepositoryAsync(output, token));
            if (error is not null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(tab.LastHealthReport))
            {
                viewModel.StatusMessage = tab.LastHealthReport;
            }

            if (tab.LastOptimizationRevertedFsmonitor)
            {
                tab.HealthSuggestionDismissed = true;
                viewModel.DismissRepositoryHealthSuggestion(tab.RepoPath);
            }
        }, "Optimize repository");
    }

    private void OnDismissHealthSuggestionClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        tab.DismissHealthSuggestion();
        viewModel.DismissRepositoryHealthSuggestion(tab.RepoPath);
    }

    private void OnCloseHealthBannerClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.CloseHealthBanner();
        }
    }

    private async void OnSettingsClick(object? sender, RoutedEventArgs e) =>
        await ShowSettingsDialogAsync();

    private async void OnStatusRepositorySettingsClick(object? sender, RoutedEventArgs e) =>
        await ShowSettingsDialogAsync("Repository");

    private async Task ShowSettingsDialogAsync(string? initialTab = null)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel)
            {
                return;
            }

            var repoPath = viewModel.ActiveTab?.RepoPath;
            if (!string.IsNullOrWhiteSpace(initialTab))
            {
                _settingsPage = initialTab;
            }

            var dialog = new SettingsDialog(
                viewModel.CreateSettingsDialogResult(repoPath),
                repoPath,
                _platformShell,
                result =>
                {
                    _settingsPage = result.Page;
                    viewModel.ApplySettingsDialogResult(result, repoPath);
                    ApplyLiveSettings(viewModel);
                },
                accepted =>
                {
                    _settingsDialog = null;
                    viewModel.EndSettingsPreview(save: accepted);
                },
                _settingsPage);
            _settingsDialog = dialog;
            viewModel.BeginSettingsPreview();
            await dialog.ShowDialog(this);
        }, "Settings");
    }

    private void ApplyLiveSettings(MainWindowViewModel viewModel)
    {
        ApplyTheme(viewModel.Theme);
        ApplyAccent(viewModel.Accent);
        ApplyFontSettings(viewModel);
        if (!string.Equals(_currentLayout, viewModel.Layout, StringComparison.Ordinal))
        {
            ApplyLayout(viewModel.Layout);
        }

        if (!string.Equals(_currentSidebarMode, ResolveSidebarMode(viewModel.SidebarMode), StringComparison.Ordinal))
        {
            ApplySidebarMode(viewModel.SidebarMode);
        }

        foreach (var tab in viewModel.Tabs)
        {
            tab.WorktreeActiveThresholdMinutes = viewModel.WorktreeActiveThresholdMinutes;
            tab.SetAutoFetchMinutes(viewModel.AutoFetchMinutes);
            var baseBranch = viewModel.GetRepositoryBaseBranch(tab.RepoPath);
            if (!string.Equals(tab.BaseBranch, baseBranch, StringComparison.Ordinal))
            {
                tab.BaseBranch = baseBranch;
                App.FireAndForget(tab.LoadHistoryAsync(), "Load history");
            }

            var ignoreDirtySubmodules = viewModel.GetRepositorySettings(tab.RepoPath).IgnoreDirtySubmodules;
            if (tab.IgnoreDirtySubmodules != ignoreDirtySubmodules)
            {
                tab.IgnoreDirtySubmodules = ignoreDirtySubmodules;
                App.FireAndForget(RefreshTabInfoSafeAsync(tab), "Refresh tab info");
            }
        }

        viewModel.ApplyRepositoryDisplayNames();
    }

    private static async Task RefreshTabInfoSafeAsync(RepoTabViewModel tab)
    {
        try
        {
            await tab.RefreshInfoAsync();
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            (Application.Current as App)?.LogCritical("Refresh tab info", exception);
        }
    }
}
