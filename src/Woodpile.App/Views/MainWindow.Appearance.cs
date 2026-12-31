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

    private static void ApplyColors(MainWindowViewModel viewModel)
    {
        if (Application.Current is App app)
        {
            app.SetAccentOverride(viewModel.Accent);
            app.SetRowHighlight(viewModel.HighlightRows);
        }
    }

    private void ApplyFontSettings(MainWindowViewModel viewModel)
    {
        var font = viewModel.UiFontSelection;
        FontFamily = string.IsNullOrWhiteSpace(font.Family)
            ? FontFamily.Default
            : new FontFamily(font.Family);
        FontStyle = FontStyle.Normal;
        FontWeight = font.Weight.ToFontWeight();
        FontStretch = FontStretch.Normal;
        var scale = Math.Clamp(font.Size, 8, 32) / 12.0;
        FontSize = 14.0 * scale;
        if (Application.Current is { } app)
        {
            app.Resources["UiFontFamily"] = FontFamily;
            app.Resources["UiFontWeight"] = font.Weight.ToFontWeight();
            foreach (var size in new[] { 9, 10, 11, 12, 13, 14, 15, 16, 24 })
            {
                app.Resources[$"UiFont{size}"] = Math.Round(size * scale, 2);
            }

            app.Resources["HistoryRowHeight"] = Math.Round(HistoryRowBaseHeight * scale, 2);
            app.Resources["HistoryRowCompactHeight"] = Math.Round(HistoryRowCompactBaseHeight * scale, 2);
            MainToolbar.InvalidateMeasure();
            UpdateCommitHeaderHeight();
            if (app is App woodpileApp)
            {
                woodpileApp.NotifyFontSettingsChanged();
            }
        }

        ApplyMinHeight(viewModel, scale);
    }

    private void ApplyMinHeight(MainWindowViewModel viewModel, double fontScale)
    {
        _baseMinHeight = WindowPlacement.MinHeight(this, _defaultMinHeight, fontScale);
        ApplyCommandLogRow(viewModel.IsCommandLogVisible);
        if (WindowState == WindowState.Normal && Height < MinHeight)
        {
            Height = MinHeight;
        }

        UpdateHeightLimits(Bounds.Height);
    }

    private async void OnOptimizeRepositoryClick(object? sender, RoutedEventArgs e)
    {
        SlowStatusButton.Flyout?.Hide();
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await OptimizeRepositoryAsync(tab);
            }
        }, "Optimize repository");
    }

    internal async Task OptimizeRepositoryFromBrowserAsync(RepoTabViewModel tab)
    {
        if (DataContext is not MainWindowViewModel viewModel || !viewModel.Tabs.Contains(tab))
        {
            return;
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        if (!ReferenceEquals(viewModel.ActiveTab, tab))
        {
            viewModel.ActiveTab = tab;
        }

        await RunUiAsync(() => OptimizeRepositoryAsync(tab), "Optimize repository");
    }

    private async Task OptimizeRepositoryAsync(RepoTabViewModel tab)
    {
        if (DataContext is not MainWindowViewModel viewModel || !viewModel.Tabs.Contains(tab))
        {
            return;
        }

        var error = await RunProgressCommandAsync(
            tab,
            ProgressTitle.For("Optimizing repository"),
            (output, token) => tab.Health.OptimizeRepositoryAsync(output, token));
        if (error is not null || !viewModel.Tabs.Contains(tab))
        {
            return;
        }

        if (!string.IsNullOrEmpty(tab.Health.LastHealthReport))
        {
            viewModel.StatusMessage = tab.Health.LastHealthReport;
        }

        if (tab.Health.LastOptimizationRevertedFsmonitor)
        {
            tab.Health.HealthSuggestionDismissed = true;
            viewModel.DismissRepositoryHealthSuggestion(tab.RepoPath);
        }
    }

    private void OnDismissHealthSuggestionClick(object? sender, RoutedEventArgs e)
    {
        SlowStatusButton.Flyout?.Hide();
        if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        tab.Health.DismissHealthSuggestion();
        viewModel.DismissRepositoryHealthSuggestion(tab.RepoPath);
    }

    private void OnCloseHealthBannerClick(object? sender, RoutedEventArgs e)
    {
        SlowStatusButton.Flyout?.Hide();
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.Health.CloseHealthBanner();
        }
    }

    private async void OnSettingsClick(object? sender, RoutedEventArgs e) =>
        await ShowSettingsDialogAsync();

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

            var session = viewModel.BeginSettingsPreview(repoPath, _ => ApplyLiveSettings(viewModel));
            try
            {
                var dialog = new SettingsDialog(
                    session,
                    repoPath,
                    _platformShell,
                    _settingsPage);
                _settingsDialog = dialog;
                await dialog.ShowDialog(this);
                _settingsPage = dialog.SelectedPage;
            }
            finally
            {
                _settingsDialog = null;
                session.Cancel();
            }
        }, "Settings");
    }

    private void ApplyLiveSettings(MainWindowViewModel viewModel)
    {
        ApplyTheme(viewModel.Theme);
        ApplyColors(viewModel);
        ApplyFontSettings(viewModel);
        if (_currentLayout != viewModel.Layout)
        {
            ApplyLayout(viewModel.Layout);
        }

        if (_currentSidebarMode != ResolveSidebarMode(viewModel.SidebarMode))
        {
            ApplySidebarMode(viewModel.SidebarMode);
        }

        foreach (var tab in viewModel.Tabs)
        {
            tab.WorktreeList.WorktreeActiveThresholdMinutes = viewModel.WorktreeActiveThresholdMinutes;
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
