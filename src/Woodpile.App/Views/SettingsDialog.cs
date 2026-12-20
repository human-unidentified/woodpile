using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Woodpile.App.ViewModels;
using Woodpile.Core.Git;

namespace Woodpile.App.Views;

public sealed class SettingsDialog : DialogBase
{
    private readonly Action<SettingsDialogResult> _onChanged;
    private readonly TextBox _gitPathBox;
    private readonly TextBlock _gitVersionText;
    private readonly TextBox _editorBox;
    private readonly TextBox _terminalBox;
    private readonly TextBox _autoFetchBox;
    private readonly ComboBox _themeBox;
    private readonly TextBox _accentBox;
    private readonly TextBox _uiFontBox;
    private readonly TextBox _diffFontBox;
    private FontSelection _uiFontSelection;
    private FontSelection _diffFontSelection;
    private readonly ComboBox _layoutBox;
    private readonly ComboBox _sidebarModeBox;
    private readonly TextBox _baseBranchBox;
    private readonly ComboBox _pullBehaviorBox;
    private readonly CheckBox _ignoreDirtySubmodulesBox;
    private readonly TextBox _tabNameBox;
    private readonly TextBox _worktreeTemplateBox;
    private readonly TextBox _worktreeThresholdBox;
    private readonly CheckBox _worktreeInitSubmodulesBox;
    private readonly CheckBox _worktreeOpenVsCodeBox;
    private string _acceptedGitPath;
    private int _gitVersionCheckVersion;
    private bool _initializing = true;

    public SettingsDialog(
        SettingsDialogResult initial,
        string? activeRepoPath,
        Action<SettingsDialogResult> onChanged,
        string? initialTab = null)
        : base("Settings")
    {
        _onChanged = onChanged;
        _initializing = true;
        Width = 720;
        Height = 620;
        MinWidth = 580;
        MinHeight = 460;

        _acceptedGitPath = initial.GitPath?.Trim() ?? string.Empty;
        _gitPathBox = new TextBox
        {
            Text = _acceptedGitPath,
            PlaceholderText = "Auto-detect git from PATH",
        };
        var findGitButton = new Button { Content = "Find..." };
        findGitButton.Click += async (_, _) =>
            await UiErrorBoundary.RunUiAsync(this, BrowseForGitAsync, "Find git executable");
        _gitPathBox.LostFocus += async (_, _) =>
            await UiErrorBoundary.RunUiAsync(this, () => UpdateGitVersionAsync(_gitPathBox.Text), "Check git version");
        _gitVersionText = new TextBlock
        {
            FontSize = ResourceDouble("UiFont11", 11),
            Foreground = ResourceBrush("WpMutedBrush"),
            Text = "Checking git...",
        };
        _editorBox = new TextBox { Text = initial.EditorCommand, PlaceholderText = "code" };
        _terminalBox = new TextBox { Text = initial.TerminalCommand, PlaceholderText = "Auto" };
        _autoFetchBox = new TextBox
        {
            Text = initial.AutoFetchMinutes.ToString(CultureInfo.InvariantCulture),
            PlaceholderText = "Minutes (0 = disabled)",
        };

        _themeBox = Combo(["System", "Light", "Dark"], initial.Theme);
        _accentBox = new TextBox { Text = initial.Accent, PlaceholderText = "System or #RRGGBB" };
        _uiFontSelection = initial.UiFont.Normalize();
        _diffFontSelection = initial.DiffFont.Normalize();
        _uiFontBox = new TextBox { Text = _uiFontSelection.DisplayName, IsReadOnly = true };
        _diffFontBox = new TextBox { Text = _diffFontSelection.DisplayName, IsReadOnly = true };
        var changeUiFontButton = new Button { Content = "Change Font..." };
        changeUiFontButton.Click += async (_, _) => await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            var selected = await new FontPickerDialog("Choose UI Font", _uiFontSelection)
                .ShowDialog<FontSelection?>(this);
            if (selected is null)
            {
                return;
            }

            _uiFontSelection = selected.Normalize();
            _uiFontBox.Text = _uiFontSelection.DisplayName;
            NotifyChanged();
        }, "Change UI font");
        var changeDiffFontButton = new Button { Content = "Change Font..." };
        changeDiffFontButton.Click += async (_, _) => await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            var selected = await new FontPickerDialog("Choose Diff Font", _diffFontSelection)
                .ShowDialog<FontSelection?>(this);
            if (selected is null)
            {
                return;
            }

            _diffFontSelection = selected.Normalize();
            _diffFontBox.Text = _diffFontSelection.DisplayName;
            NotifyChanged();
        }, "Change diff font");
        var uiFontRow = FontRow(_uiFontBox, changeUiFontButton);
        var diffFontRow = FontRow(_diffFontBox, changeDiffFontButton);
        _layoutBox = Combo(["Bottom", "Right", "Off"], initial.LayoutMode);
        _sidebarModeBox = Combo(["Pinned", "Collapsed", "AutoHide"], initial.SidebarMode);

        var hasRepository = !string.IsNullOrWhiteSpace(activeRepoPath);
        _tabNameBox = new TextBox
        {
            Text = initial.RepositoryDisplayName,
            PlaceholderText = "Uses folder name when empty",
            IsEnabled = hasRepository,
        };
        _baseBranchBox = new TextBox
        {
            Text = initial.RepositoryBaseBranch,
            PlaceholderText = "Auto (develop / main / master)",
            IsEnabled = hasRepository,
        };
        _pullBehaviorBox = Combo(["ff-only", "merge", "rebase"], initial.RepositoryPullBehavior);
        _pullBehaviorBox.IsEnabled = hasRepository;
        _ignoreDirtySubmodulesBox = new CheckBox
        {
            Content = "Ignore dirty submodules in status",
            IsChecked = initial.RepositoryIgnoreDirtySubmodules,
            IsEnabled = hasRepository,
        };

        _worktreeTemplateBox = new TextBox
        {
            Text = initial.WorktreePathTemplate,
            PlaceholderText = ".worktrees/{branch}",
        };
        _worktreeThresholdBox = new TextBox
        {
            Text = initial.WorktreeActiveThresholdMinutes.ToString(CultureInfo.InvariantCulture),
        };
        _worktreeInitSubmodulesBox = new CheckBox
        {
            Content = "Initialize submodules by default",
            IsChecked = initial.WorktreeInitSubmodules,
        };
        _worktreeOpenVsCodeBox = new CheckBox
        {
            Content = $"{PlatformText.OpenInEditor(initial.EditorCommand)} by default",
            IsChecked = initial.WorktreeOpenInVsCode,
        };

        var gitRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        gitRow.Children.Add(_gitPathBox);
        Grid.SetColumn(findGitButton, 1);
        findGitButton.Margin = new Thickness(6, 0, 0, 0);
        gitRow.Children.Add(findGitButton);

        var general = Panel(
            ("Git executable", gitRow),
            (string.Empty, _gitVersionText),
            ("Editor command", _editorBox),
            ("Terminal command", _terminalBox),
            ("Auto-fetch interval (minutes)", _autoFetchBox));
        var appearance = Panel(
            ("Theme", _themeBox),
            ("Accent (System or #RRGGBB)", _accentBox),
            ("UI font", uiFontRow),
            ("Diff font", diffFontRow),
            ("Default layout", _layoutBox),
            ("Sidebar mode", _sidebarModeBox));
        var repositoryPath = new TextBlock
        {
            Text = hasRepository ? activeRepoPath! : "No active repository.",
            Foreground = ResourceBrush("WpMutedBrush"),
            TextTrimming = Avalonia.Media.TextTrimming.PrefixCharacterEllipsis,
        };
        if (hasRepository)
        {
            ToolTip.SetTip(repositoryPath, activeRepoPath!);
        }

        var repository = Panel(
            ("Repository", repositoryPath),
            ("Tab name", _tabNameBox),
            ("Base branch", _baseBranchBox),
            ("Pull behavior", _pullBehaviorBox),
            (string.Empty, _ignoreDirtySubmodulesBox));
        var worktree = Panel(
            ("Path template", _worktreeTemplateBox),
            ("Active threshold (minutes)", _worktreeThresholdBox),
            (string.Empty, _worktreeInitSubmodulesBox),
            (string.Empty, _worktreeOpenVsCodeBox));

        var tabItems = new[]
        {
            new TabItem { Header = "General", Content = Scroll(general) },
            new TabItem { Header = "Appearance", Content = Scroll(appearance) },
            new TabItem { Header = "Repository", Content = Scroll(repository) },
            new TabItem { Header = "Worktree", Content = Scroll(worktree) },
        };
        var tabs = new TabControl { ItemsSource = tabItems };
        if (!string.IsNullOrEmpty(initialTab))
        {
            var index = Array.FindIndex(
                tabItems,
                tab => string.Equals(tab.Header as string, initialTab, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                tabs.SelectedIndex = index;
            }
        }

        SetBody(tabs);
        AddPrimaryButton("Close", () => Close(), isDefault: true, isCancel: true);

        foreach (var box in new[]
                 {
                     _editorBox, _terminalBox, _autoFetchBox, _accentBox,
                     _tabNameBox, _baseBranchBox, _worktreeTemplateBox, _worktreeThresholdBox,
                 })
        {
            box.TextChanged += (_, _) => NotifyChanged();
        }

        foreach (var combo in new[]
                 {
                     _themeBox, _layoutBox, _sidebarModeBox, _pullBehaviorBox,
                 })
        {
            combo.SelectionChanged += (_, _) => NotifyChanged();
        }

        foreach (var check in new[]
                 {
                     _ignoreDirtySubmodulesBox, _worktreeInitSubmodulesBox, _worktreeOpenVsCodeBox,
                 })
        {
            check.IsCheckedChanged += (_, _) => NotifyChanged();
        }

        _initializing = false;
        App.FireAndForget(UpdateGitVersionAsync(initial.GitPath), "Check git version");
    }

    private async Task BrowseForGitAsync()
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select git executable",
            AllowMultiple = false,
        });
        if (files.Count == 0)
        {
            return;
        }

        _gitPathBox.Text = files[0].Path.LocalPath;
        await UpdateGitVersionAsync(_gitPathBox.Text);
    }

    private async Task UpdateGitVersionAsync(string? configuredPath)
    {
        var checkVersion = ++_gitVersionCheckVersion;
        var normalizedPath = configuredPath?.Trim() ?? string.Empty;
        _gitVersionText.Text = "Checking git...";
        _gitVersionText.Foreground = ResourceBrush("WpMutedBrush");
        try
        {
            var location = await new GitLocator().LocateAsync(
                string.IsNullOrWhiteSpace(normalizedPath) ? null : normalizedPath);
            if (checkVersion != _gitVersionCheckVersion)
            {
                return;
            }

            if (!GitVersionRequirement.IsSupported(location.Version))
            {
                _gitPathBox.Text = _acceptedGitPath;
                _gitVersionText.Text = GitVersionRequirement.TooOldSettingsMessage(location.Version);
                _gitVersionText.Foreground = ResourceBrush("WpDangerBrush");
                return;
            }

            var pathChanged = !string.Equals(_acceptedGitPath, normalizedPath, StringComparison.Ordinal);
            _acceptedGitPath = normalizedPath;
            if (!string.Equals(_gitPathBox.Text, normalizedPath, StringComparison.Ordinal))
            {
                _gitPathBox.Text = normalizedPath;
            }

            _gitVersionText.Text = $"Git {location.Version}";
            if (pathChanged)
            {
                NotifyChanged();
            }
        }
        catch (Exception exception) when (exception is GitNotFoundException or ArgumentException)
        {
            if (checkVersion != _gitVersionCheckVersion)
            {
                return;
            }

            _gitVersionText.Text = $"Git not found: {exception.Message}";
            _gitVersionText.Foreground = ResourceBrush("WpMutedBrush");
            if (!string.Equals(_acceptedGitPath, normalizedPath, StringComparison.Ordinal))
            {
                _acceptedGitPath = normalizedPath;
                NotifyChanged();
            }
        }
    }

    private void NotifyChanged()
    {
        if (_initializing)
        {
            return;
        }

        _onChanged(BuildResult());
    }

    private SettingsDialogResult BuildResult() =>
        new(
            _acceptedGitPath,
            _editorBox.Text?.Trim() ?? string.Empty,
            _terminalBox.Text?.Trim() ?? string.Empty,
            ParseInt(_autoFetchBox.Text, 10, 0, 1440),
            _themeBox.SelectedItem as string ?? "System",
            _accentBox.Text?.Trim() ?? "System",
            _uiFontSelection,
            _diffFontSelection,
            _layoutBox.SelectedItem as string ?? "Bottom",
            _sidebarModeBox.SelectedItem as string ?? "Pinned",
            _tabNameBox.Text?.Trim() ?? string.Empty,
            _baseBranchBox.Text?.Trim() ?? string.Empty,
            _pullBehaviorBox.SelectedItem as string ?? "ff-only",
            _ignoreDirtySubmodulesBox.IsChecked == true,
            _worktreeTemplateBox.Text?.Trim() ?? ".worktrees/{branch}",
            ParseInt(_worktreeThresholdBox.Text, 10, 1, 1440),
            _worktreeInitSubmodulesBox.IsChecked == true,
            _worktreeOpenVsCodeBox.IsChecked == true);

    private static Grid FontRow(TextBox box, Button button)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(box);
        Grid.SetColumn(button, 1);
        button.Margin = new Thickness(6, 0, 0, 0);
        grid.Children.Add(button);
        return grid;
    }

    private static ComboBox Combo(IReadOnlyList<string> items, string selected) =>
        new()
        {
            ItemsSource = items,
            SelectedItem = items.Contains(selected, StringComparer.OrdinalIgnoreCase)
                ? items.First(item => string.Equals(item, selected, StringComparison.OrdinalIgnoreCase))
                : items.FirstOrDefault(),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

    private static StackPanel Panel(params (string Label, Control Control)[] rows)
    {
        var panel = new StackPanel { Spacing = 4 };
        foreach (var (label, control) in rows)
        {
            if (label.Length > 0)
            {
                panel.Children.Add(new TextBlock { Text = label, FontSize = ResourceDouble("UiFont12", 12), Margin = new Thickness(0, 6, 0, 0) });
            }

            panel.Children.Add(control);
        }

        return panel;
    }

    private static ScrollViewer Scroll(Control content) =>
        new()
        {
            Content = new Border { Padding = new Thickness(14), Child = content },
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

    private static double ParseDouble(string? text, double fallback, double min, double max) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
        && double.IsFinite(value)
            ? Math.Clamp(value, min, max)
            : fallback;

    private static int ParseInt(string? text, int fallback, int min, int max) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : fallback;
}
