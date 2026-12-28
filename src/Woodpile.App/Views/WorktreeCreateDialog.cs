using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;
using Woodpile.Platform.Text;

namespace Woodpile.App.Views;

public sealed class WorktreeCreateDialog : DialogBase
{
    private const string NewBranchMode = "New branch";
    private const string ExistingBranchMode = "Existing branch";

    private readonly string _mainPath;
    private readonly string? _pathTemplate;
    private readonly RefNameField _newBranchBox;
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
        string? selectedCommitSha,
        string? preselectedExistingBranch,
        string? pathTemplate,
        bool defaultInitSubmodules,
        bool defaultOpenInVsCode,
        string? editorCommand,
        Func<string, CancellationToken, Task<bool>>? validateName = null)
        : base("New worktree", DialogSizing.Fixed(600))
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
            var shortSha = ShaText.ShortSha(selectedCommitSha);
            basePoints.Add(($"Commit {shortSha}", selectedCommitSha));
        }

        _basePoints = basePoints.ToDictionary(pair => pair.Display, pair => pair.Value, StringComparer.Ordinal);

        _existingMode = !string.IsNullOrWhiteSpace(preselectedExistingBranch)
            && localBranches.Contains(preselectedExistingBranch, StringComparer.Ordinal);

        _newBranchBox = new RefNameField(
            localBranches,
            validateName,
            emptyMessage: "Enter a new branch name.")
        {
            PlaceholderText = "feature/my-task",
        };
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
            Classes = { "mono", "muted" },
        };
        _agentBox = new TextBox { PlaceholderText = "agent-1" };
        _taskBox = new TextBox { PlaceholderText = "Fix the login form" };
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
            Spacing = UiTokens.Space(8),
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
            Spacing = UiTokens.Space(12),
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
        _newBranchBox.Changed += UpdateState;
        _existingBranchBox.SelectionChanged += (_, _) =>
        {
            _edited = true;
            UpdateState();
        };
        Closed += (_, _) => _newBranchBox.CancelPending();

        UpdateMode();
    }

    private void UpdateMode()
    {
        _newBranchForm.IsVisible = !_existingMode;
        _existingBranchForm.IsVisible = _existingMode;
        UpdateState();
    }

    private (string Branch, string? Error) Validate()
    {
        if (_existingMode)
        {
            var existingBranch = _existingBranchBox.SelectedItem as string ?? string.Empty;
            if (string.IsNullOrWhiteSpace(existingBranch))
            {
                return (existingBranch, "Choose an existing branch.");
            }

            var existingPath = WorktreeOps.BuildWorktreePath(_mainPath, existingBranch, _pathTemplate);
            return (existingBranch, Directory.Exists(existingPath) ? $"Folder already exists: {existingPath}" : null);
        }

        var branch = _newBranchBox.TrimmedName;
        if (branch.Length == 0)
        {
            return (branch, _newBranchBox.Error ?? "Enter a new branch name.");
        }

        if (_newBranchBox.Error is not null)
        {
            return (branch, _newBranchBox.Error);
        }

        var path = WorktreeOps.BuildWorktreePath(_mainPath, branch, _pathTemplate);
        return (branch, Directory.Exists(path) ? $"Folder already exists: {path}" : null);
    }

    private void UpdateState()
    {
        var validation = Validate();
        var error = _existingMode
            ? (_edited ? validation.Error : null)
            : _newBranchBox.VisibleError ?? (_edited ? validation.Error : null);
        var showError = error is not null;
        if (!_existingMode && showError)
        {
            _newBranchBox.Classes.Set("error", true);
        }
        else
        {
            _newBranchBox.Classes.Set("error", false);
        }

        SetFooterText(error, isError: showError);
        _createButton.IsEnabled = validation.Error is null && (_existingMode || _newBranchBox.IsValid);
        _pathPreview.Text = validation.Branch.Length > 0
            ? WorktreeOps.BuildWorktreePath(_mainPath, validation.Branch, _pathTemplate)
            : WorktreeOps.BuildWorktreePath(_mainPath, "<branch>", _pathTemplate);
    }

    private void Submit()
    {
        var validation = Validate();
        if (validation.Error is not null || (!_existingMode && !_newBranchBox.CanAccept))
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
