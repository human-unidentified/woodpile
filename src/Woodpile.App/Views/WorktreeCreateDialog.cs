using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.Core.Ops;

namespace Woodpile.App.Views;

public sealed class WorktreeCreateDialog : DialogBase
{
    private const string NewBranchMode = "New branch";
    private const string ExistingBranchMode = "Existing branch";

    private readonly string _mainPath;
    private readonly string? _pathTemplate;
    private readonly TextBox _newBranchBox;
    private readonly ComboBox _existingBranchBox;
    private readonly ComboBox _basePointBox;
    private readonly TextBlock _pathPreview;
    private readonly TextBox _agentBox;
    private readonly TextBox _taskBox;
    private readonly CheckBox _initSubmodulesBox;
    private readonly CheckBox _openVsCodeBox;
    private readonly StackPanel _newBranchForm;
    private readonly StackPanel _existingBranchForm;
    private readonly Button _createButton;
    private readonly IReadOnlyDictionary<string, string> _basePoints;
    private bool _existingMode;
    private bool _edited;

    public WorktreeCreateDialog(
        string mainPath,
        string? currentBranch,
        IReadOnlyList<string> localBranches,
        string? selectedCommitSha = null,
        string? preselectedExistingBranch = null,
        string? pathTemplate = null,
        bool defaultInitSubmodules = true,
        bool defaultOpenInVsCode = false,
        string? editorCommand = null)
        : base("New worktree", DialogSize.Medium)
    {
        _mainPath = mainPath;
        _pathTemplate = pathTemplate;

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

        _existingMode = !string.IsNullOrWhiteSpace(preselectedExistingBranch)
            && localBranches.Contains(preselectedExistingBranch, StringComparer.Ordinal);

        _newBranchBox = new TextBox { PlaceholderText = "feature/my-task" };
        _existingBranchBox = new ComboBox
        {
            ItemsSource = localBranches,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        if (_existingMode && preselectedExistingBranch is not null)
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
            FontFamily = Mono,
            FontSize = ResourceDouble("UiFont12", 12),
            Foreground = ResourceBrush("WpMutedBrush"),
        };
        _agentBox = new TextBox { PlaceholderText = "Agent name (optional)" };
        _taskBox = new TextBox { PlaceholderText = "Task description (optional)" };
        _initSubmodulesBox = Option(
            "Initialize submodules",
            null,
            defaultInitSubmodules,
            "Initializes submodules in the new worktree (git submodule update --init).");
        _openVsCodeBox = Option(
            PlatformText.OpenInEditor(editorCommand),
            null,
            defaultOpenInVsCode,
            "Opens the new worktree in the editor after creation.");

        _newBranchForm = Form();
        AddRow(
            _newBranchForm,
            "Branch name",
            _newBranchBox,
            "Name of the new branch for this worktree (git worktree add -b <name>).");
        AddRow(
            _newBranchForm,
            "Start from",
            _basePointBox,
            "Branch or commit where the new branch starts (git worktree add -b <name> <start-point>).");

        _existingBranchForm = Form();
        AddRow(
            _existingBranchForm,
            "Branch",
            _existingBranchBox,
            "Existing local branch to check out in the new worktree (git worktree add <path> <branch>).");

        var folderForm = Form();
        AddRow(folderForm, "Folder", _pathPreview);

        var labelsHeader = new TextBlock { Text = "AGENT LABELS (OPTIONAL)" };
        labelsHeader.Classes.Add("sh");
        var agentForm = Form();
        AddRow(agentForm, "Agent", _agentBox, "Optional agent name stored in the worktree labels.");
        AddRow(agentForm, "Task", _taskBox, "Optional task description stored in the worktree labels.");
        var labelsBox = Box(new StackPanel
        {
            Spacing = 8,
            Children = { labelsHeader, agentForm },
        });

        var optionPanel = Options(_initSubmodulesBox, _openVsCodeBox);

        var modeControl = Segmented(
            [NewBranchMode, ExistingBranchMode],
            _existingMode ? ExistingBranchMode : NewBranchMode,
            selected =>
            {
                _existingMode = string.Equals(selected, ExistingBranchMode, StringComparison.Ordinal);
                UpdateMode();
            },
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [NewBranchMode] = "Creates a new branch and checks it out in the new worktree (git worktree add -b <name>).",
                [ExistingBranchMode] = "Checks out an existing local branch in the new worktree (git worktree add <path> <branch>).",
            });

        SetBody(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                modeControl,
                _newBranchForm,
                _existingBranchForm,
                folderForm,
                labelsBox,
                optionPanel,
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        _createButton = AddPrimaryButton("Create", Submit);

        _newBranchBox.TextChanged += (_, _) =>
        {
            _edited = true;
            UpdateState();
        };
        _existingBranchBox.SelectionChanged += (_, _) =>
        {
            _edited = true;
            UpdateState();
        };

        UpdateMode();
    }

    private void UpdateMode()
    {
        _newBranchForm.IsVisible = !_existingMode;
        _existingBranchForm.IsVisible = _existingMode;
        UpdateState();
    }

    private (string Branch, string Path, string? Error) Validate()
    {
        var branch = _existingMode
            ? _existingBranchBox.SelectedItem as string ?? string.Empty
            : _newBranchBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(branch))
        {
            return (branch, string.Empty, _existingMode ? "Choose an existing branch." : "Enter a new branch name.");
        }

        var path = WorktreeOps.BuildWorktreePath(_mainPath, branch, _pathTemplate);
        if (Directory.Exists(path))
        {
            return (branch, path, $"Folder already exists: {path}");
        }

        return (branch, path, null);
    }

    private void UpdateState()
    {
        var validation = Validate();
        var showError = _edited && validation.Error is not null;
        if (!_existingMode && showError)
        {
            if (!_newBranchBox.Classes.Contains("error"))
            {
                _newBranchBox.Classes.Add("error");
            }
        }
        else
        {
            _newBranchBox.Classes.Remove("error");
        }

        SetFooterText(showError ? validation.Error : null, isError: showError);
        _createButton.IsEnabled = validation.Error is null;
        _pathPreview.Text = validation.Branch.Length > 0
            ? WorktreeOps.BuildWorktreePath(_mainPath, validation.Branch, _pathTemplate)
            : WorktreeOps.BuildWorktreePath(_mainPath, "<branch>", _pathTemplate);
    }

    private void Submit()
    {
        var validation = Validate();
        if (validation.Error is not null)
        {
            UpdateState();
            return;
        }

        var basePoint = _existingMode ? null : GetSelectedBasePoint();
        Close(new WorktreeCreateDialogResult(
            validation.Branch,
            _existingMode,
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
}
