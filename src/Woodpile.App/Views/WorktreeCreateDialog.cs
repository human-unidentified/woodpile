using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.Core.Ops;

namespace Woodpile.App.Views;

public sealed class WorktreeCreateDialog : Window
{
    private readonly string _mainPath;
    private readonly string? _pathTemplate;
    private readonly RadioButton _newBranchRadio;
    private readonly RadioButton _existingBranchRadio;
    private readonly TextBox _newBranchBox;
    private readonly ComboBox _existingBranchBox;
    private readonly ComboBox _basePointBox;
    private readonly TextBlock _pathPreview;
    private readonly TextBlock _errorText;
    private readonly TextBox _agentBox;
    private readonly TextBox _taskBox;
    private readonly CheckBox _initSubmodulesBox;
    private readonly CheckBox _openVsCodeBox;
    private readonly IReadOnlyDictionary<string, string> _basePoints;

    public WorktreeCreateDialog(
        string mainPath,
        string? currentBranch,
        IReadOnlyList<string> localBranches,
        string? selectedCommitSha = null,
        string? preselectedExistingBranch = null,
        string? pathTemplate = null,
        bool defaultInitSubmodules = true,
        bool defaultOpenInVsCode = false)
    {
        _mainPath = mainPath;
        _pathTemplate = pathTemplate;
        Title = "New worktree";
        Width = 500;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var basePoints = new List<(string Display, string Value)>();
        var effectiveCurrent = string.IsNullOrWhiteSpace(currentBranch) ? "HEAD" : currentBranch;
        basePoints.Add((effectiveCurrent, effectiveCurrent));
        foreach (var branch in localBranches
                     .Where(branch => !string.Equals(branch, effectiveCurrent, StringComparison.Ordinal))
                     .Distinct(StringComparer.Ordinal))
        {
            basePoints.Add((branch, branch));
        }

        if (!string.IsNullOrWhiteSpace(selectedCommitSha))
        {
            var shortSha = selectedCommitSha.Length > 7 ? selectedCommitSha[..7] : selectedCommitSha;
            basePoints.Add(($"Commit {shortSha}", selectedCommitSha));
        }

        _basePoints = basePoints.ToDictionary(pair => pair.Display, pair => pair.Value, StringComparer.Ordinal);

        _newBranchRadio = new RadioButton { Content = "New branch", GroupName = "WorktreeBranchMode", IsChecked = true };
        _existingBranchRadio = new RadioButton
        {
            Content = "Existing branch",
            GroupName = "WorktreeBranchMode",
            IsEnabled = localBranches.Count > 0,
        };
        if (!string.IsNullOrWhiteSpace(preselectedExistingBranch) && localBranches.Contains(preselectedExistingBranch, StringComparer.Ordinal))
        {
            _existingBranchRadio.IsChecked = true;
            _newBranchRadio.IsChecked = false;
        }

        _newBranchBox = new TextBox { PlaceholderText = "feature/my-task" };
        _existingBranchBox = new ComboBox
        {
            ItemsSource = localBranches,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        if (!string.IsNullOrWhiteSpace(preselectedExistingBranch) && localBranches.Contains(preselectedExistingBranch, StringComparer.Ordinal))
        {
            _existingBranchBox.SelectedItem = preselectedExistingBranch;
        }
        else if (localBranches.Count > 0)
        {
            _existingBranchBox.SelectedIndex = 0;
        }

        _basePointBox = new ComboBox
        {
            ItemsSource = basePoints.Select(pair => pair.Display).ToList(),
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _pathPreview = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono"),
            FontSize = 11,
        };
        _errorText = new TextBlock
        {
            Foreground = Brushes.Red,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };
        _agentBox = new TextBox { PlaceholderText = "Agent name (optional)" };
        _taskBox = new TextBox { PlaceholderText = "Task description (optional)" };
        _initSubmodulesBox = new CheckBox { Content = "Initialize submodules", IsChecked = defaultInitSubmodules };
        _openVsCodeBox = new CheckBox { Content = "Open in VS Code", IsChecked = defaultOpenInVsCode };

        _newBranchBox.TextChanged += (_, _) => UpdatePathPreview();
        _existingBranchBox.SelectionChanged += (_, _) => UpdatePathPreview();
        _newBranchRadio.IsCheckedChanged += (_, _) => UpdateMode();
        _existingBranchRadio.IsCheckedChanged += (_, _) => UpdateMode();

        var createButton = new Button { Content = "Create", IsDefault = true };
        var cancelButton = new Button { Content = "Cancel", IsCancel = true };
        createButton.Click += (_, _) => Submit();
        cancelButton.Click += (_, _) => Close(null);

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Branch" },
                _newBranchRadio,
                _newBranchBox,
                _existingBranchRadio,
                _existingBranchBox,
                new TextBlock { Text = "Base point" },
                _basePointBox,
                new TextBlock { Text = "Path" },
                _pathPreview,
                new TextBlock { Text = "Agent" },
                _agentBox,
                new TextBlock { Text = "Task" },
                _taskBox,
                _initSubmodulesBox,
                _openVsCodeBox,
                _errorText,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Margin = new Thickness(0, 8, 0, 0),
                    Children = { cancelButton, createButton },
                },
            },
        };

        UpdateMode();
        UpdatePathPreview();
    }

    private void UpdateMode()
    {
        var existing = _existingBranchRadio.IsChecked == true;
        _newBranchBox.IsEnabled = !existing;
        _existingBranchBox.IsEnabled = existing;
        _basePointBox.IsEnabled = !existing;
        UpdatePathPreview();
    }

    private void UpdatePathPreview()
    {
        var existing = _existingBranchRadio.IsChecked == true;
        var branch = existing
            ? _existingBranchBox.SelectedItem as string ?? string.Empty
            : _newBranchBox.Text?.Trim() ?? string.Empty;
        _pathPreview.Text = branch.Length > 0
            ? WorktreeOps.BuildWorktreePath(_mainPath, branch, _pathTemplate)
            : WorktreeOps.BuildWorktreePath(_mainPath, "<branch>", _pathTemplate);
    }

    private void Submit()
    {
        var existing = _existingBranchRadio.IsChecked == true;
        var branch = existing
            ? _existingBranchBox.SelectedItem as string
            : _newBranchBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(branch))
        {
            ShowError(existing ? "Choose an existing branch." : "Enter a new branch name.");
            return;
        }

        var path = WorktreeOps.BuildWorktreePath(_mainPath, branch, _pathTemplate);
        if (Directory.Exists(path))
        {
            ShowError($"Folder already exists: {path}");
            return;
        }

        var basePoint = existing ? null : GetSelectedBasePoint();
        Close(new WorktreeCreateDialogResult(
            branch,
            existing,
            basePoint,
            _agentBox.Text?.Trim() ?? string.Empty,
            _taskBox.Text?.Trim() ?? string.Empty,
            _initSubmodulesBox.IsChecked == true,
            _openVsCodeBox.IsChecked == true));
    }

    private string? GetSelectedBasePoint()
    {
        if (_basePointBox.SelectedItem is string display
            && _basePoints.TryGetValue(display, out var value))
        {
            return value;
        }

        return null;
    }

    private void ShowError(string message)
    {
        _errorText.Text = message;
        _errorText.IsVisible = true;
    }
}
