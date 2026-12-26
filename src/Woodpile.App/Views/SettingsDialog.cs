using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.Git.Running;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;
using Woodpile.Platform.Tools;

namespace Woodpile.App.Views;

public sealed class SettingsDialog : DialogBase
{
    private const int GitCheckDelayMilliseconds = 400;
    private const int GitCheckTimeoutSeconds = 10;
    private const string AccentErrorText = "Accent color must be a color in #RRGGBB format.";
    private const string AutoFetchErrorText = "Fetch automatically must be a whole number from 0 to 1440.";
    private const string ThresholdErrorText = "Active threshold must be a whole number from 1 to 1440.";
    private const string SystemAccent = "System";
    private const string FilesAsTreeHint =
        "Shows changed files in folders in commit details, commit comparison and Changes.";
    private const string HighlightRowsHint =
        "Changes the color of the row under the pointer in the history, the sidebar and the lists. Buttons and menus always react.";
    private static readonly string[] Pages = ["General", "External tools", "Appearance", "Repository", "Worktrees"];
    private static readonly string[] ThemeLabels = ["System", "Light", "Dark"];
    private static readonly string[] LayoutLabels = ["Bottom", "Right", "Off"];
    private static readonly string[] SidebarLabels = ["Pinned", "Collapsed", "Auto-hide"];
    private static readonly string[] PullBehaviorLabels = ["Fast-forward only", "Merge", "Rebase"];
    private static readonly string[] AccentSwatches = [SystemAccent, .. AccentPresets.Values];

    private readonly IPlatformShell _platformShell;
    private readonly SettingsPreviewSession<SettingsDialogResult> _session;
    private readonly Button _okButton;
    private readonly ListBox _pageList;
    private readonly TextBlock _pageTitle;
    private readonly ScrollViewer _pageScroll;
    private readonly List<(string Page, Border Stripe, TextBlock Label)> _navItems = [];
    private readonly Dictionary<string, Control> _pageContent = new(StringComparer.Ordinal);
    private string _selectedPage = "General";
    private readonly TextBox _gitPathBox;
    private readonly TextBlock _gitVersionText;
    private readonly TextBlock _gitPathText;
    private readonly TextBox _editorBox;
    private readonly TextBox _terminalBox;
    private readonly CheckBox _autoFetchCheck;
    private readonly NumericUpDown _autoFetchNumber;
    private readonly ExternalToolEditor _diffToolEditor;
    private readonly ExternalToolEditor _mergeToolEditor;
    private readonly SyntaxSettingsEditor _syntaxEditor;
    private readonly CheckBox _commitGuideCheck;
    private readonly CheckBox _branchesAsTreeBox;
    private readonly CheckBox _filesAsTreeBox;
    private readonly CheckBox _highlightRowsBox;
    private readonly NumericUpDown _commitGuideNumber;
    private int _autoFetchMinutes;
    private int _worktreeThresholdMinutes;
    private bool _autoFetchInvalid;
    private bool _thresholdInvalid;
    private bool _syncingNumber;
    private string _theme;
    private readonly TextBox _accentBox;
    private readonly List<(string Value, Border Ring)> _accentSwatches = [];
    private string _currentAccent;
    private bool _accentInvalid;
    private bool _updatingAccent;
    private readonly TextBlock _uiFontDescription;
    private readonly TextBlock _diffFontDescription;
    private FontSelection _uiFontSelection;
    private FontSelection _diffFontSelection;
    private string _layoutMode;
    private string _sidebarMode;
    private readonly TextBox _baseBranchBox;
    private string _pullBehavior;
    private readonly CheckBox _ignoreDirtySubmodulesBox;
    private readonly TextBox _tabNameBox;
    private readonly TextBox _worktreeTemplateBox;
    private readonly NumericUpDown _worktreeThresholdNumber;
    private readonly CheckBox _worktreeInitSubmodulesBox;
    private readonly CheckBox _worktreeOpenVsCodeBox;
    private string _acceptedGitPath;
    private CancellationTokenSource? _gitCheckCts;
    private bool _updatingGitPath;
    private string? _gitPathError;
    private bool _gitCheckPending;
    private bool _accepted;
    private bool _closed;
    private bool _initializing = true;

    public string SelectedPage => _selectedPage;

    public SettingsDialog(
        SettingsPreviewSession<SettingsDialogResult> session,
        string? activeRepoPath,
        IPlatformShell platformShell,
        string? initialTab = null)
        : base("Settings", new DialogSizing(880, 660, 800, 600, DialogResize.Both))
    {
        _platformShell = platformShell;
        _session = session;
        var initial = session.Snapshot;
        _initializing = true;

        _acceptedGitPath = initial.GitPath?.Trim() ?? string.Empty;
        _gitPathBox = new TextBox
        {
            Text = _acceptedGitPath,
            PlaceholderText = "Auto-detect from PATH",
        };
        var findGitButton = CreateRowButton("Browse…");
        findGitButton.Click += async (_, _) =>
            await UiErrorBoundary.RunUiAsync(this, BrowseForGitAsync, "Browse git executable");
        _gitVersionText = new TextBlock
        {
            Text = "Checking git...",
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 2,
            Classes = { "caption", "muted" },
        };
        _gitPathText = new TextBlock
        {
            TextTrimming = TextTrimming.PrefixCharacterEllipsis,
            Margin = new Thickness(UiTokens.Space(4), 0, 0, 0),
            Classes = { "caption", "muted" },
        };
        _editorBox = new TextBox
        {
            Text = initial.EditorCommand,
            PlaceholderText = Settings.GeneralSettings.DefaultEditorCommand,
            Classes = { "mono" },
        };
        _terminalBox = new TextBox { Text = initial.TerminalCommand, PlaceholderText = "Auto" };

        _theme = NormalizeOption(initial.Theme, ThemeLabels, Settings.UiSettings.DefaultTheme);
        _currentAccent = NormalizeAccentValue(initial.Accent);
        _accentBox = WithWidth(new TextBox
        {
            Text = _currentAccent == SystemAccent ? string.Empty : _currentAccent,
            PlaceholderText = "#RRGGBB",
            Classes = { "mono" },
        }, 96);

        _uiFontSelection = initial.UiFont.Normalize();
        _diffFontSelection = initial.DiffFont.Normalize();
        _uiFontDescription = Description(FormatFont(_uiFontSelection));
        _diffFontDescription = Description(FormatFont(_diffFontSelection));
        var changeUiFontButton = CreateRowButton("Change…");
        changeUiFontButton.Click += async (_, _) => await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            var selected = await new FontPickerDialog("Choose UI Font", _uiFontSelection)
                .ShowDialog<FontSelection?>(this);
            if (selected is null)
            {
                return;
            }

            _uiFontSelection = selected.Normalize();
            UpdateFontDescription(_uiFontDescription, _uiFontSelection);
            NotifyChanged();
        }, "Change UI font");
        var resetUiFontButton = CreateRowButton("Reset", ghost: true);
        resetUiFontButton.Click += async (_, _) => await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            var defaultFont = DefaultUiFont();
            if (_uiFontSelection == defaultFont || !await ConfirmFontResetAsync("interface", defaultFont))
            {
                return;
            }

            _uiFontSelection = defaultFont;
            UpdateFontDescription(_uiFontDescription, _uiFontSelection);
            NotifyChanged();
        }, "Reset UI font");
        var changeDiffFontButton = CreateRowButton("Change…");
        changeDiffFontButton.Click += async (_, _) => await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            var selected = await new FontPickerDialog("Choose Diff Font", _diffFontSelection)
                .ShowDialog<FontSelection?>(this);
            if (selected is null)
            {
                return;
            }

            _diffFontSelection = selected.Normalize();
            UpdateFontDescription(_diffFontDescription, _diffFontSelection);
            NotifyChanged();
        }, "Change diff font");
        var resetDiffFontButton = CreateRowButton("Reset", ghost: true);
        resetDiffFontButton.Click += async (_, _) => await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            var defaultFont = DefaultDiffFont();
            if (_diffFontSelection == defaultFont || !await ConfirmFontResetAsync("diff", defaultFont))
            {
                return;
            }

            _diffFontSelection = defaultFont;
            UpdateFontDescription(_diffFontDescription, _diffFontSelection);
            NotifyChanged();
        }, "Reset diff font");
        var uiFontButtons = ButtonPair(changeUiFontButton, resetUiFontButton);
        var diffFontButtons = ButtonPair(changeDiffFontButton, resetDiffFontButton);

        _layoutMode = NormalizeOption(initial.LayoutMode, LayoutLabels, Settings.LayoutSettings.DefaultMode);
        _sidebarMode = NormalizeSidebarValue(initial.SidebarMode);
        _pullBehavior = NormalizePullValue(initial.RepositoryPullBehavior);

        var hasRepository = !string.IsNullOrWhiteSpace(activeRepoPath);
        _tabNameBox = new TextBox
        {
            Text = initial.RepositoryDisplayName,
            PlaceholderText = "Uses folder name when empty",
        };
        _baseBranchBox = new TextBox
        {
            Text = initial.RepositoryBaseBranch,
            PlaceholderText = "Auto (develop / main / master)",
            IsEnabled = hasRepository,
        };
        _ignoreDirtySubmodulesBox = WithHint(new CheckBox
        {
            Content = string.Empty,
            IsChecked = initial.RepositoryIgnoreDirtySubmodules,
            IsEnabled = hasRepository,
        }, "Does not show a submodule as changed when only its working copy has changes.");

        _worktreeTemplateBox = new TextBox
        {
            Text = initial.WorktreePathTemplate,
            PlaceholderText = Settings.WorktreeSettings.DefaultPathTemplate,
            Classes = { "mono" },
        };
        _worktreeThresholdMinutes = initial.WorktreeActiveThresholdMinutes;
        _worktreeThresholdNumber = CreateMinutesNumber(_worktreeThresholdMinutes, 1, 1440);
        _worktreeInitSubmodulesBox = WithHint(new CheckBox
        {
            Content = string.Empty,
            IsChecked = initial.WorktreeInitSubmodules,
        }, "Initializes submodules when a new worktree is created.");
        _worktreeOpenVsCodeBox = WithHint(new CheckBox
        {
            Content = string.Empty,
            IsChecked = initial.WorktreeOpenInVsCode,
        }, "Opens a new worktree in the editor by default.");

        _autoFetchMinutes = initial.AutoFetchMinutes;
        _autoFetchCheck = WithHint(new CheckBox
        {
            Content = string.Empty,
            IsChecked = _autoFetchMinutes > 0,
        }, "Background fetch of all remotes. 0 turns it off.");
        _autoFetchNumber = CreateMinutesNumber(_autoFetchMinutes, 0, 1440);
        _autoFetchNumber.IsEnabled = _autoFetchCheck.IsChecked == true;

        _branchesAsTreeBox = WithHint(new CheckBox
        {
            Content = string.Empty,
            IsChecked = initial.BranchesAsTree,
        }, "Local branches as folders. Remote branches are always shown as folders.");
        _filesAsTreeBox = WithHint(new CheckBox
        {
            Content = string.Empty,
            IsChecked = initial.FilesAsTree,
        }, FilesAsTreeHint);
        _highlightRowsBox = WithHint(new CheckBox
        {
            Content = string.Empty,
            IsChecked = initial.HighlightRows,
        }, HighlightRowsHint);
        _commitGuideCheck = WithHint(new CheckBox
        {
            Content = string.Empty,
            IsChecked = initial.ShowCommitGuide,
        }, "Shows a vertical line in the commit message box. The same number is the limit of the subject counter.");
        _commitGuideNumber = CreateMinutesNumber(initial.CommitGuideColumn, 20, 200);
        _commitGuideNumber.ClipValueToMinMax = true;
        _commitGuideNumber.IsEnabled = _commitGuideCheck.IsChecked == true;

        var gitControl = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        gitControl.Children.Add(_gitPathBox);
        Grid.SetColumn(findGitButton, 1);
        findGitButton.Margin = new Thickness(UiTokens.Space(8), 0, 0, 0);
        gitControl.Children.Add(findGitButton);
        var gitStatus = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        gitStatus.Children.Add(_gitVersionText);
        Grid.SetColumn(_gitPathText, 1);
        gitStatus.Children.Add(_gitPathText);
        var gitRow = new FormRow(
            "Git executable",
            "Leave empty to use git from PATH.",
            new StackPanel
            {
                Spacing = UiTokens.Space(4),
                Children = { gitControl, gitStatus },
            },
            EditorWidth.Fill,
            "Full path to git. Leave empty to use git from PATH.",
            alignTop: true);
        var editorRow = new FormRow(
            "Editor command",
            "Opens files and conflicts. Example: code",
            _editorBox,
            EditorWidth.Fill,
            "Command that opens a file or folder, for example: code, rider, \"C:\\Tools\\ed.exe\" -n.");
        var terminalRow = new FormRow(
            "Terminal command",
            "Empty = system default terminal.",
            _terminalBox,
            EditorWidth.Fill,
            "Command that opens a terminal in the repository folder. Leave empty to use the system terminal.");
        var autoFetchControl = NumberWithUnit(_autoFetchCheck, _autoFetchNumber, "min");
        var autoFetchRow = new FormRow(
            "Fetch automatically",
            "Runs git fetch for open tabs in the background.",
            autoFetchControl,
            EditorWidth.Auto,
            "Background fetch of all remotes. 0 turns it off.");
        _pageContent["General"] = new FormPage(
            Card(gitRow, editorRow, terminalRow),
            Card(autoFetchRow));

        _diffToolEditor = new ExternalToolEditor(ExternalToolKind.Diff, initial.DiffTool, BrowseForProgramAsync, NotifyChanged);
        _mergeToolEditor = new ExternalToolEditor(ExternalToolKind.Merge, initial.MergeTool, BrowseForProgramAsync, NotifyChanged);
        _pageContent["External tools"] = new FormPage(
            Card([.. _diffToolEditor.Rows]),
            Card([.. _mergeToolEditor.Rows]));

        var themeControl = Segmented(ThemeLabels, _theme, selected =>
        {
            _theme = selected;
            NotifyChanged();
        });
        var swatchesPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = UiTokens.Space(4),
        };
        foreach (var swatch in AccentSwatches)
        {
            swatchesPanel.Children.Add(CreateAccentSwatch(swatch));
        }

        var accentPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = UiTokens.Space(8),
        };
        accentPanel.Children.Add(swatchesPanel);
        accentPanel.Children.Add(_accentBox);
        var themeRow = new FormRow(
            "Theme",
            "System follows the Windows setting.",
            themeControl,
            EditorWidth.Auto,
            "Color theme of the application. System follows the operating system setting.");
        var accentRow = new FormRow(
            "Accent color",
            "Used for the primary button, HEAD badge and links.",
            accentPanel,
            EditorWidth.Auto,
            "Accent color for the primary button, HEAD badge and links. Use System or a #RRGGBB value.");
        var uiFontSettingRow = new FormRow(
            "Interface font",
            _uiFontDescription,
            uiFontButtons,
            EditorWidth.Auto,
            "Font used for interface text. Reset returns the default font.");
        var diffFontSettingRow = new FormRow(
            "Diff font",
            _diffFontDescription,
            diffFontButtons,
            EditorWidth.Auto,
            "Font used for diffs and file contents. Reset returns the default font.");
        var layoutControl = Segmented(LayoutLabels, _layoutMode, selected =>
        {
            _layoutMode = selected;
            NotifyChanged();
        });
        var layoutRow = new FormRow(
            "Details panel",
            $"Where commit details and diff appear. {Shortcuts.Modifier}+1 / 2 / 3",
            layoutControl,
            EditorWidth.Auto,
            "Where commit details and diff appear.");
        var sidebarControl = Segmented(
            SidebarLabels,
            SidebarLabel(_sidebarMode),
            selected =>
            {
                _sidebarMode = NormalizeSidebarValue(selected);
                NotifyChanged();
            });
        var sidebarRow = new FormRow(
            "Sidebar",
            $"Auto-hide shows the sidebar on hover. {Shortcuts.Modifier}+B",
            sidebarControl,
            EditorWidth.Auto,
            "How the sidebar is shown. Auto-hide shows it on hover.");
        var commitGuideRow = new FormRow(
            "Commit message guide",
            "Line and subject counter limit, in characters.",
            NumberWithUnit(_commitGuideCheck, _commitGuideNumber, "characters"),
            EditorWidth.Auto,
            "Shows a vertical line in the commit message box. The same number is the limit of the subject counter.");
        var branchesAsTreeRow = new FormRow(
            "Show branches as tree",
            "Local branches as folders in the sidebar.",
            _branchesAsTreeBox,
            EditorWidth.Auto,
            "Local branches as folders. Remote branches are always shown as folders.");
        var filesAsTreeRow = new FormRow(
            "Show changed files as tree",
            "Files as folders in commit details and commit comparison.",
            _filesAsTreeBox,
            EditorWidth.Auto,
            FilesAsTreeHint);
        var highlightRowsRow = new FormRow(
            "Highlight rows under the pointer",
            "In the history, the sidebar and the lists.",
            _highlightRowsBox,
            EditorWidth.Auto,
            HighlightRowsHint);
        _syntaxEditor = new SyntaxSettingsEditor(initial.Syntax, NotifyChanged);
        _pageContent["Appearance"] = new FormPage(
            Card(themeRow, accentRow),
            Card(uiFontSettingRow, diffFontSettingRow),
            Card(_syntaxEditor.Rows),
            Card(commitGuideRow),
            Card(layoutRow, sidebarRow),
            Card(branchesAsTreeRow, filesAsTreeRow, highlightRowsRow));

        if (hasRepository)
        {
            var context = RepositoryContext(activeRepoPath!);
            var tabNameRow = new FormRow(
                "Tab name",
                "Name shown on the tab. Empty = folder name.",
                _tabNameBox,
                EditorWidth.Medium,
                "Name shown on the repository tab. Leave empty to use the folder name.");
            var baseBranchRow = new FormRow(
                "Base branch",
                "Target for \"merge into base\" and worktree diff.",
                _baseBranchBox,
                EditorWidth.Medium,
                "Branch used as the default base for new worktrees and for comparison. Usually main or develop.");
            var pullBehaviorControl = Segmented(
                PullBehaviorLabels,
                PullLabel(_pullBehavior),
                selected =>
                {
                    _pullBehavior = PullValue(selected);
                    NotifyChanged();
                });
            var pullBehaviorRow = new FormRow(
                "Pull behavior",
                "Default mode in the Pull dialog.",
                pullBehaviorControl,
                EditorWidth.Auto,
                "Default mode in the Pull dialog.");
            var ignoreDirtyRow = new FormRow(
                "Ignore dirty submodules",
                "Faster status in repositories with many submodules.",
                _ignoreDirtySubmodulesBox,
                EditorWidth.Auto,
                "Does not show a submodule as changed when only its working copy has changes.");
            _pageContent["Repository"] = new FormPage(context, Card(tabNameRow, baseBranchRow, pullBehaviorRow, ignoreDirtyRow));
        }
        else
        {
            var empty = new TextBlock
            {
                Text = "Open a repository to change its settings.",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Classes = { "muted" },
            };
            var emptyPage = new Grid
            {
                Children = { empty },
            };
            _pageContent["Repository"] = emptyPage;
        }

        var folderTemplateRow = new FormRow(
            "Folder template",
            "{branch} is the branch name with / replaced by -. {repo} is the repository folder.",
            _worktreeTemplateBox,
            EditorWidth.Fill,
            "Folder for new worktrees. {repo} is the repository folder, {branch} is the branch name with \"/\" replaced by \"-\".");
        var thresholdRow = new FormRow(
            "Active threshold",
            "A worktree is \"active\" if it changed in the last N minutes.",
            NumberWithUnit(_worktreeThresholdNumber, "min"),
            EditorWidth.Auto,
            "A worktree is shown as active when a file in it changed within this time.");
        var initSubmodulesRow = new FormRow(
            "Initialize submodules",
            "Default for the New worktree dialog.",
            _worktreeInitSubmodulesBox,
            EditorWidth.Auto,
            "Initializes submodules when a new worktree is created.");
        var openVsCodeRow = new FormRow(
            "Open in VS Code",
            "Default for the New worktree dialog.",
            _worktreeOpenVsCodeBox,
            EditorWidth.Auto,
            "Opens a new worktree in the editor by default.");
        _pageContent["Worktrees"] = new FormPage(
            Card(folderTemplateRow, thresholdRow),
            Card(initSubmodulesRow, openVsCodeRow));

        var navGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Margin = new Thickness(UiTokens.Space(8), UiTokens.Space(12)),
        };
        _pageList = new ListBox
        {
            Background = Brushes.Transparent,
        };
        _pageList.Classes.Add("flat");
        _pageList.Classes.Add("nav");
        var navItems = new List<Control>();
        foreach (var page in Pages)
        {
            var stripe = WithWidth(new Border(), 3);
            stripe.Classes.Add("navStripe");
            var label = new TextBlock
            {
                Text = page,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(UiTokens.Space(12), 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Classes = { "body" },
            };
            var item = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("3,*"),
                Height = 30,
            };
            item.Children.Add(stripe);
            Grid.SetColumn(label, 1);
            item.Children.Add(label);
            _navItems.Add((page, stripe, label));
            navItems.Add(item);
        }

        _pageList.ItemsSource = navItems;
        navGrid.Children.Add(_pageList);

        var links = new StackPanel { Spacing = UiTokens.Space(2) };
        var paths = AppPaths.ForCurrentProcess();
        var openSettingsButton = CreateLinkButton("Open settings file");
        openSettingsButton.Click += async (_, _) =>
            await UiErrorBoundary.RunUiAsync(
                this,
                () =>
                {
                    _platformShell.OpenFile(paths.SettingsPath);
                    return Task.CompletedTask;
                },
                "Open settings file");
        var openLogsButton = CreateLinkButton("Open logs folder");
        openLogsButton.Click += async (_, _) =>
            await UiErrorBoundary.RunUiAsync(
                this,
                () =>
                {
                    Directory.CreateDirectory(paths.LogsDirectory);
                    _platformShell.OpenFolder(paths.LogsDirectory);
                    return Task.CompletedTask;
                },
                "Open logs folder");
        links.Children.Add(openSettingsButton);
        links.Children.Add(openLogsButton);
        Grid.SetRow(links, 1);
        navGrid.Children.Add(links);

        var navPane = new Border
        {
            [!Border.BackgroundProperty] = new DynamicResourceExtension("WpPaneBrush"),
            Child = navGrid,
            Classes = { "lineRight" },
        };

        _pageTitle = new TextBlock
        {
            Margin = new Thickness(0, 0, 0, UiTokens.Space(12)),
            Classes = { "heading" },
        };
        _pageScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = ScrollGutter,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        var pane = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Margin = new Thickness(UiTokens.Space(16), UiTokens.Space(16), UiTokens.Space(16), 0),
        };
        pane.Children.Add(_pageTitle);
        Grid.SetRow(_pageScroll, 1);
        pane.Children.Add(_pageScroll);

        var layout = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto, MinWidth = 176 },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
        };
        layout.Children.Add(navPane);
        Grid.SetColumn(pane, 1);
        layout.Children.Add(pane);
        SetBody(layout);

        AddCancelButton();
        _okButton = AddPrimaryButton("OK", Accept);

        _pageList.SelectionChanged += (_, _) =>
        {
            var index = _pageList.SelectedIndex;
            if (index >= 0 && index < Pages.Length)
            {
                SelectPage(Pages[index], notify: !_initializing);
            }
        };

        var initialPage = Pages.FirstOrDefault(page =>
                string.Equals(page, initialTab, StringComparison.OrdinalIgnoreCase))
            ?? Pages.FirstOrDefault(page =>
                string.Equals(page, initial.Page, StringComparison.OrdinalIgnoreCase))
            ?? Pages[0];
        SelectPage(initialPage, notify: false);
        _pageList.SelectedIndex = Array.IndexOf(Pages, initialPage);
        UpdateAccentSwatches();
        UpdateValidationState();

        _gitPathBox.TextChanged += (_, _) =>
        {
            if (!_updatingGitPath)
            {
                ScheduleGitVersionCheck();
            }
        };

        foreach (var box in new[]
                 {
                     _editorBox, _terminalBox,
                     _tabNameBox, _baseBranchBox, _worktreeTemplateBox,
                 })
        {
            box.TextChanged += (_, _) => NotifyChanged();
        }

        _accentBox.TextChanged += (_, _) =>
        {
            if (_updatingAccent || _initializing)
            {
                return;
            }

            ApplyAccentText();
        };

        foreach (var check in new[]
                 {
                     _ignoreDirtySubmodulesBox, _worktreeInitSubmodulesBox, _worktreeOpenVsCodeBox, _branchesAsTreeBox,
                     _filesAsTreeBox, _highlightRowsBox,
                 })
        {
            check.IsCheckedChanged += (_, _) => NotifyChanged();
        }

        _commitGuideCheck.IsCheckedChanged += (_, _) =>
        {
            _commitGuideNumber.IsEnabled = _commitGuideCheck.IsChecked == true;
            NotifyChanged();
        };
        _commitGuideNumber.ValueChanged += (_, _) => NotifyChanged();

        _autoFetchCheck.IsCheckedChanged += (_, _) =>
        {
            _autoFetchNumber.IsEnabled = _autoFetchCheck.IsChecked == true;
            ValidateAutoFetchText(forceNotify: true);
        };

        _autoFetchNumber.ValueChanged += (_, e) =>
        {
            if (_syncingNumber)
            {
                return;
            }

            if (e.NewValue is decimal raw && TryConvertMinutes(raw, 0, 1440, out var value))
            {
                _autoFetchMinutes = value;
                _autoFetchInvalid = false;
                SyncNumberText(_autoFetchNumber, value);
                UpdateValidationState();
                NotifyChanged();
            }
            else if (e.NewValue is not null)
            {
                _autoFetchInvalid = true;
                UpdateValidationState();
            }
        };
        _autoFetchNumber.PropertyChanged += (_, e) =>
        {
            if (e.Property == NumericUpDown.TextProperty && !_syncingNumber)
            {
                ValidateAutoFetchText(forceNotify: false);
            }
        };
        _worktreeThresholdNumber.ValueChanged += (_, e) =>
        {
            if (_syncingNumber)
            {
                return;
            }

            if (e.NewValue is decimal raw && TryConvertMinutes(raw, 1, 1440, out var value))
            {
                _worktreeThresholdMinutes = value;
                _thresholdInvalid = false;
                SyncNumberText(_worktreeThresholdNumber, value);
                UpdateValidationState();
                NotifyChanged();
            }
            else if (e.NewValue is not null)
            {
                _thresholdInvalid = true;
                UpdateValidationState();
            }
        };
        _worktreeThresholdNumber.PropertyChanged += (_, e) =>
        {
            if (e.Property == NumericUpDown.TextProperty && !_syncingNumber)
            {
                ValidateThresholdText(forceNotify: false);
            }
        };

        _initializing = false;
        ScheduleGitVersionCheck(delay: false);
        Closed += (_, _) =>
        {
            _closed = true;
            _gitCheckCts?.Cancel();
            _gitCheckCts?.Dispose();
            _gitCheckCts = null;
            if (!_accepted)
            {
                _session.Cancel();
            }
        };
    }

    private void SelectPage(string page, bool notify)
    {
        if (!_pageContent.TryGetValue(page, out var content))
        {
            return;
        }

        var pageChanged = !string.Equals(_selectedPage, page, StringComparison.Ordinal);
        _selectedPage = page;
        _pageTitle.Text = page;
        _pageScroll.Content = content;
        foreach (var (itemPage, stripe, label) in _navItems)
        {
            var selected = string.Equals(itemPage, page, StringComparison.Ordinal);
            SetClass(stripe, "selected", selected);
            label.Classes.Set("strong", selected);
        }

        if (notify && pageChanged)
        {
            NotifyChanged();
        }
    }

    private Control CreateAccentSwatch(string value)
    {
        var button = WithWidth(new Button
        {
            Height = 20,
            Background = value == SystemAccent
                ? CreateSystemSwatchBrush()
                : CreateColorBrush(value),
        }, 20);
        button.Classes.Add("swatch");
        button.Click += (_, _) => SelectAccent(value);
        var ring = WithWidth(new Border
        {
            Height = 24,
            Child = button,
        }, 24);
        ring.Classes.Add("swatchRing");
        ToolTip.SetTip(ring, value == SystemAccent
            ? "Use the system accent color."
            : $"Use accent color {value}.");
        _accentSwatches.Add((value, ring));
        return ring;
    }

    private static IBrush CreateSystemSwatchBrush()
    {
        var stops = new GradientStops();
        var presets = AccentPresets.Values;
        for (var index = 0; index <= presets.Count; index++)
        {
            if (Color.TryParse(presets[index % presets.Count], out var color))
            {
                stops.Add(new GradientStop(color, (float)index / presets.Count));
            }
        }

        return new ConicGradientBrush { GradientStops = stops };
    }

    private static IBrush CreateColorBrush(string hex)
    {
        return Color.TryParse(hex, out var color)
            ? new SolidColorBrush(color)
            : Brushes.Transparent;
    }

    private void SelectAccent(string value)
    {
        _updatingAccent = true;
        try
        {
            _currentAccent = value;
            _accentBox.Text = value == SystemAccent ? string.Empty : value;
            _accentInvalid = false;
        }
        finally
        {
            _updatingAccent = false;
        }

        UpdateAccentSwatches();
        UpdateValidationState();
        NotifyChanged();
    }

    private void ApplyAccentText()
    {
        var text = _accentBox.Text?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            _currentAccent = SystemAccent;
            _accentInvalid = false;
        }
        else if (TryNormalizeHex(text, out var normalized))
        {
            _currentAccent = normalized;
            _accentInvalid = false;
        }
        else
        {
            _accentInvalid = true;
        }

        UpdateAccentSwatches();
        UpdateValidationState();
        if (!_accentInvalid)
        {
            NotifyChanged();
        }
    }

    private void ValidateAutoFetchText(bool forceNotify)
    {
        if (_autoFetchCheck.IsChecked != true)
        {
            _autoFetchInvalid = false;
            UpdateValidationState();
            if (forceNotify)
            {
                NotifyChanged();
            }

            return;
        }

        if (!TryParseMinutes(_autoFetchNumber.Text, 0, 1440, out var value))
        {
            _autoFetchInvalid = true;
            UpdateValidationState();
            return;
        }

        var changed = _autoFetchMinutes != value;
        _autoFetchMinutes = value;
        _autoFetchInvalid = false;
        UpdateValidationState();
        if (changed || forceNotify)
        {
            NotifyChanged();
        }
    }

    private void ValidateThresholdText(bool forceNotify)
    {
        if (!TryParseMinutes(_worktreeThresholdNumber.Text, 1, 1440, out var value))
        {
            _thresholdInvalid = true;
            UpdateValidationState();
            return;
        }

        var changed = _worktreeThresholdMinutes != value;
        _worktreeThresholdMinutes = value;
        _thresholdInvalid = false;
        UpdateValidationState();
        if (changed || forceNotify)
        {
            NotifyChanged();
        }
    }

    private void UpdateAccentSwatches()
    {
        foreach (var (value, ring) in _accentSwatches)
        {
            var selected = value == SystemAccent
                ? _currentAccent == SystemAccent
                : string.Equals(value, _currentAccent, StringComparison.OrdinalIgnoreCase);
            SetClass(ring, "selected", selected);
        }
    }

    private void UpdateValidationState()
    {
        SetClass(_accentBox, "error", _accentInvalid);
        SetClass(_autoFetchNumber, "error", _autoFetchInvalid);
        SetClass(_worktreeThresholdNumber, "error", _thresholdInvalid);
        UpdateFooter();
        _okButton.IsEnabled = !_autoFetchInvalid
            && !_accentInvalid
            && !_thresholdInvalid
            && _gitPathError is null
            && !_gitCheckPending;
    }

    private void UpdateFooter()
    {
        if (_autoFetchInvalid)
        {
            SetFooterText(AutoFetchErrorText, isError: true);
            return;
        }

        if (_accentInvalid)
        {
            SetFooterText(AccentErrorText, isError: true);
            return;
        }

        if (_thresholdInvalid)
        {
            SetFooterText(ThresholdErrorText, isError: true);
            return;
        }

        if (_gitPathError is not null)
        {
            SetFooterText(_gitPathError, isError: true);
            return;
        }

        SetFooterText(null);
    }

    private static Control RepositoryContext(string repoPath)
    {
        var pathText = new TextBlock
        {
            Text = repoPath,
            TextTrimming = TextTrimming.PrefixCharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "mono", "strong" },
        };
        ToolTip.SetTip(pathText, repoPath);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
        };
        var prefix = new TextBlock
        {
            Text = "These settings apply only to ",
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "caption", "muted" },
        };
        grid.Children.Add(prefix);
        Grid.SetColumn(pathText, 1);
        grid.Children.Add(pathText);
        return grid;
    }
    private Border Card(params Control[] rows)
    {
        var panel = new StackPanel();
        for (var index = 0; index < rows.Length; index++)
        {
            if (index > 0)
            {
                panel.Children.Add(new Border { Classes = { "divider" } });
            }

            panel.Children.Add(rows[index]);
        }

        return new Border { Child = panel, Classes = { "card", "flush" } };
    }

    private TextBlock Description(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Classes = { "caption", "muted" },
    };

    private static NumericUpDown CreateMinutesNumber(int value, int min, int max)
    {
        var number = WithWidth(new NumericUpDown
        {
            Minimum = min,
            Maximum = max,
            Increment = 1,
            Value = value,
            FormatString = "0",
            ParsingNumberStyle = NumberStyles.Integer,
            ClipValueToMinMax = false,
        }, 120);
        number.Text = value.ToString(CultureInfo.InvariantCulture);
        return number;
    }

    private void SyncNumberText(NumericUpDown number, int value)
    {
        var text = value.ToString(CultureInfo.InvariantCulture);
        if (string.Equals(number.Text, text, StringComparison.Ordinal))
        {
            return;
        }

        _syncingNumber = true;
        try
        {
            number.Text = text;
        }
        finally
        {
            _syncingNumber = false;
        }
    }

    private static StackPanel NumberWithUnit(Control number, string unit) =>
        NumberWithUnit(number, unit, null);

    private static StackPanel NumberWithUnit(Control number, string unit, Control? leading)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = UiTokens.Space(8),
        };
        if (leading is not null)
        {
            panel.Children.Add(leading);
        }

        panel.Children.Add(number);
        panel.Children.Add(new TextBlock
        {
            Text = unit,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "caption", "muted" },
        });
        return panel;
    }

    private static StackPanel NumberWithUnit(Control leading, Control number, string unit) =>
        NumberWithUnit(number, unit, leading);

    private static string FormatFont(FontSelection selection)
    {
        var family = string.IsNullOrWhiteSpace(selection.Family)
            ? "System default"
            : selection.Family;
        return $"{family}, {selection.Weight}, {selection.Size.ToString("0.#", CultureInfo.InvariantCulture)}";
    }

    private static void UpdateFontDescription(TextBlock description, FontSelection selection)
    {
        var text = FormatFont(selection);
        description.Text = text;
    }

    private static FontSelection DefaultUiFont()
    {
        var defaults = new Settings.UiSettings();
        return new FontSelection(
            defaults.UiFontFamily,
            defaults.UiFontSize,
            FontSelection.ParseWeight(defaults.UiFontWeight)).Normalize();
    }

    private static FontSelection DefaultDiffFont()
    {
        var defaults = new Settings.UiSettings();
        return new FontSelection(
            defaults.DiffFontFamily,
            defaults.DiffFontSize,
            FontSelection.ParseWeight(defaults.DiffFontWeight)).Normalize();
    }

    private static string NormalizeOption(string? value, IReadOnlyList<string> options, string fallback) =>
        options.FirstOrDefault(option => string.Equals(option, value, StringComparison.OrdinalIgnoreCase))
        ?? fallback;

    private static string NormalizeSidebarValue(string? value)
    {
        if (string.Equals(value, "Collapsed", StringComparison.OrdinalIgnoreCase))
        {
            return "Collapsed";
        }

        if (string.Equals(value, "AutoHide", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "Auto-hide", StringComparison.OrdinalIgnoreCase))
        {
            return "AutoHide";
        }

        return Settings.SidebarSettings.DefaultMode;
    }

    private static string SidebarLabel(string value) => value == "AutoHide" ? "Auto-hide" : value;

    private static string NormalizePullValue(string? value)
    {
        if (string.Equals(value, "merge", StringComparison.OrdinalIgnoreCase))
        {
            return "merge";
        }

        if (string.Equals(value, "rebase", StringComparison.OrdinalIgnoreCase))
        {
            return "rebase";
        }

        return Settings.RepositorySettings.DefaultPullBehavior;
    }

    private static string PullLabel(string value) => value switch
    {
        "merge" => "Merge",
        "rebase" => "Rebase",
        _ => "Fast-forward only",
    };

    private static string PullValue(string label) => label switch
    {
        "Merge" => "merge",
        "Rebase" => "rebase",
        _ => Settings.RepositorySettings.DefaultPullBehavior,
    };

    private static string NormalizeAccentValue(string? accent)
    {
        var value = accent?.Trim() ?? string.Empty;
        if (value.Length == 0 || string.Equals(value, SystemAccent, StringComparison.OrdinalIgnoreCase))
        {
            return SystemAccent;
        }

        return TryNormalizeHex(value, out var normalized) ? normalized : SystemAccent;
    }

    private static bool TryNormalizeHex(string text, out string normalized)
    {
        normalized = string.Empty;
        if (text.Length != 7 || text[0] != '#')
        {
            return false;
        }

        for (var index = 1; index < text.Length; index++)
        {
            if (!Uri.IsHexDigit(text[index]))
            {
                return false;
            }
        }

        normalized = text.ToUpperInvariant();
        return true;
    }

    private void SetGitPathText(string text)
    {
        _updatingGitPath = true;
        try
        {
            _gitPathBox.Text = text;
        }
        finally
        {
            _updatingGitPath = false;
        }
    }

    private void ScheduleGitVersionCheck(bool delay = true)
    {
        _gitCheckCts?.Cancel();
        _gitCheckCts?.Dispose();
        var cts = new CancellationTokenSource();
        _gitCheckCts = cts;
        var path = _gitPathBox.Text;
        _gitCheckPending = !string.Equals(path?.Trim() ?? string.Empty, _acceptedGitPath, StringComparison.Ordinal);
        UpdateValidationState();
        App.FireAndForget(CheckGitVersionAsync(path, delay, cts.Token), "Check git version");
    }

    private async Task CheckGitVersionAsync(string? configuredPath, bool delay, CancellationToken cancellationToken)
    {
        try
        {
            if (delay)
            {
                await Task.Delay(GitCheckDelayMilliseconds, cancellationToken);
            }

            var timedOut = await TimeLimitedCheck.RunAsync(
                token => UpdateGitVersionAsync(configuredPath, token),
                TimeSpan.FromSeconds(GitCheckTimeoutSeconds),
                cancellationToken);
            if (timedOut)
            {
                _gitPathError = GitCheckTimeout.ErrorFor(configuredPath, _acceptedGitPath, GitCheckTimeoutSeconds);
                if (_gitPathError is null)
                {
                    SetGitStatus($"Git did not answer in {GitCheckTimeoutSeconds} seconds. The saved path stays.", "muted");
                }
                else
                {
                    SetGitStatus(_gitPathError, "danger");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                _gitCheckPending = false;
                UpdateValidationState();
            }
        }
    }

    private async Task<string?> BrowseForProgramAsync(string title)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null)
        {
            return null;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
        });
        return files.Count == 0 ? null : files[0].Path.LocalPath;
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

        SetGitPathText(files[0].Path.LocalPath);
        ScheduleGitVersionCheck(delay: false);
    }

    private void SetGitStatus(string text, string statusClass, string? path = null)
    {
        var isMessage = path is null;
        Grid.SetColumnSpan(_gitVersionText, isMessage ? 2 : 1);
        _gitVersionText.TextWrapping = isMessage ? TextWrapping.Wrap : TextWrapping.NoWrap;
        _gitVersionText.Text = text;
        _gitPathText.Text = path ?? string.Empty;
        foreach (var label in new[] { _gitVersionText, _gitPathText })
        {
            label.Classes.Set("muted", statusClass == "muted");
            label.Classes.Set("ok", statusClass == "ok");
            label.Classes.Set("danger", statusClass == "danger");
        }

        var tip = path is null ? text : $"{text} {path}";
        ToolTip.SetTip(_gitVersionText, tip);
        ToolTip.SetTip(_gitPathText, tip);
    }

    private async Task UpdateGitVersionAsync(string? configuredPath, CancellationToken cancellationToken)
    {
        var normalizedPath = configuredPath?.Trim() ?? string.Empty;
        SetGitStatus("Checking git...", "muted");
        try
        {
            var locator = new GitLocator();
            if (normalizedPath.Length > 0 && locator.FindConfiguredExecutable(normalizedPath) is null)
            {
                _gitPathError = $"File not found: {normalizedPath}";
                SetGitStatus(_gitPathError, "danger");
                return;
            }

            var location = normalizedPath.Length == 0
                ? await locator.LocateAsync(null, cancellationToken)
                : await locator.LocateConfiguredAsync(normalizedPath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (!GitVersionRequirement.IsSupported(location.Version))
            {
                _gitPathError = null;
                SetGitPathText(_acceptedGitPath);
                SetGitStatus(GitVersionRequirement.TooOldSettingsMessage(location.Version), "danger");
                return;
            }

            var pathChanged = !string.Equals(_acceptedGitPath, normalizedPath, StringComparison.Ordinal);
            _gitPathError = null;
            _acceptedGitPath = normalizedPath;
            if (!string.Equals(_gitPathBox.Text, normalizedPath, StringComparison.Ordinal))
            {
                SetGitPathText(normalizedPath);
            }

            SetGitStatus($"\u2713 Git {location.Version} \u00b7", "ok", location.ExecutablePath);
            if (pathChanged)
            {
                NotifyChanged();
            }
        }
        catch (Exception exception) when (exception is GitNotFoundException or ArgumentException)
        {
            cancellationToken.ThrowIfCancellationRequested();

            _gitPathError = ViewErrors.Failed("Git was not found at this path. Choose the git executable.", exception);
            SetGitStatus(_gitPathError, "danger");
        }
    }

    private async Task<bool> ConfirmFontResetAsync(string fontName, FontSelection defaultFont) =>
        await new ConfirmDialog(
            "Reset font",
            $"Reset the {fontName} font?",
            $"The font changes to the default: {FormatFont(defaultFont)}.",
            "Reset",
            dangerous: false).ShowDialog<bool>(this);

    private void Accept()
    {
        if (!_okButton.IsEnabled)
        {
            return;
        }

        _accepted = true;
        _session.Accept(BuildResult());
        Close();
    }

    private void NotifyChanged()
    {
        if (_initializing || _closed)
        {
            return;
        }

        _session.Change(BuildResult());
    }

    private SettingsDialogResult BuildResult() =>
        new(
            _acceptedGitPath,
            _editorBox.Text?.Trim() ?? string.Empty,
            _terminalBox.Text?.Trim() ?? string.Empty,
            _autoFetchCheck.IsChecked == true ? _autoFetchMinutes : 0,
            _theme,
            _currentAccent,
            _uiFontSelection,
            _diffFontSelection,
            _layoutMode,
            _sidebarMode,
            _tabNameBox.Text?.Trim() ?? string.Empty,
            _baseBranchBox.Text?.Trim() ?? string.Empty,
            _pullBehavior,
            _ignoreDirtySubmodulesBox.IsChecked == true,
            _worktreeTemplateBox.Text?.Trim() ?? Settings.WorktreeSettings.DefaultPathTemplate,
            _worktreeThresholdMinutes,
            _worktreeInitSubmodulesBox.IsChecked == true,
            _worktreeOpenVsCodeBox.IsChecked == true)
        {
            Page = _selectedPage,
            ShowCommitGuide = _commitGuideCheck.IsChecked == true,
            BranchesAsTree = _branchesAsTreeBox.IsChecked == true,
            FilesAsTree = _filesAsTreeBox.IsChecked == true,
            HighlightRows = _highlightRowsBox.IsChecked == true,
            Syntax = _syntaxEditor.Value,
            CommitGuideColumn = (int)(_commitGuideNumber.Value ?? Settings.CommitSettings.DefaultGuideColumn),
            DiffTool = _diffToolEditor.Choice,
            MergeTool = _mergeToolEditor.Choice,
        };

    private static StackPanel ButtonPair(params Control[] buttons)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = UiTokens.Space(8),
        };
        foreach (var button in buttons)
        {
            panel.Children.Add(button);
        }

        return panel;
    }

    private static Button CreateRowButton(string text, bool ghost = false)
    {
        var button = new Button { Content = text };
        if (ghost)
        {
            button.Classes.Add("flat");
            button.Padding = new Thickness(UiTokens.Space(8), UiTokens.Space(4));
        }
        else
        {
            button.Classes.Add("outline");
        }

        return button;
    }

    private static Button CreateLinkButton(string text)
    {
        var button = new Button { Content = text };
        button.Classes.Add("flat");
        button.Classes.Add("link");
        return button;
    }

    private static void SetClass(Control control, string name, bool enabled)
    {
        if (enabled)
        {
            if (!control.Classes.Contains(name))
            {
                control.Classes.Add(name);
            }
        }
        else
        {
            control.Classes.Remove(name);
        }
    }

    private static bool TryParseMinutes(string? text, int min, int max, out int value)
    {
        value = 0;
        if (!int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            || parsed < min
            || parsed > max)
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private static bool TryConvertMinutes(decimal value, int min, int max, out int result)
    {
        result = 0;
        if (value != decimal.Truncate(value) || value < min || value > max)
        {
            return false;
        }

        result = (int)value;
        return true;
    }
}
