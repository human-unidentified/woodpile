using Avalonia.Controls;
using Woodpile.App.Themes;
using Woodpile.Platform.Tools;

namespace Woodpile.App.Views;

internal sealed class ExternalToolEditor
{
    private const string NotSetLabel = "Not set";
    private const string CustomLabel = "Custom";

    private readonly ExternalToolKind _kind;
    private readonly ComboBox _combo;
    private readonly TextBox _pathBox;
    private readonly TextBox _argumentsBox;
    private readonly Button _browseButton;
    private string _customArguments;
    private bool _updating = true;

    public ExternalToolEditor(
        ExternalToolKind kind,
        ExternalToolChoice initial,
        Func<string, Task<string?>> browseForProgram,
        Action changed)
    {
        _kind = kind;
        var isDiff = kind == ExternalToolKind.Diff;
        var noun = isDiff ? "diff" : "merge";
        _customArguments = string.IsNullOrWhiteSpace(initial.Arguments) ? DefaultCustomArguments : initial.Arguments;

        var labels = new List<string> { NotSetLabel };
        labels.AddRange(ExternalToolCatalog.Tools.Select(tool => tool.Name));
        labels.Add(CustomLabel);
        _combo = new ComboBox { ItemsSource = labels, MinWidth = 220 };
        _pathBox = new TextBox { Text = initial.Path, Classes = { "mono" } };
        _argumentsBox = new TextBox { Classes = { "mono" } };

        _browseButton = new Button { Content = "Browse…", Classes = { "outline" } };
        _browseButton.Click += async (_, _) =>
        {
            var path = await browseForProgram(isDiff ? "Select the diff program" : "Select the merge program");
            if (path is not null)
            {
                _pathBox.Text = path;
            }
        };
        var pathControl = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = UiTokens.Space(8) };
        pathControl.Children.Add(_pathBox);
        Grid.SetColumn(_browseButton, 1);
        pathControl.Children.Add(_browseButton);

        var toolHint = isDiff
            ? "Program that opens the diff of a file. Custom lets you set the program and its arguments."
            : "Program that resolves a conflicted file. Custom lets you set the program and its arguments.";
        var shortcutText = isDiff
            ? $"Opens the selected file with {Shortcuts.Modifier}+D."
            : "Opens from a conflicted file in Changes.";
        var placeholders = isDiff ? "$LOCAL, $REMOTE" : "$LOCAL, $REMOTE, $BASE, $MERGED";
        Rows =
        [
            new FormRow(
                isDiff ? "External diff tool" : "Merge tool",
                shortcutText,
                _combo,
                EditorWidth.Auto,
                toolHint),
            new FormRow(
                $"Program for {noun}",
                "Empty = find the program automatically.",
                pathControl,
                EditorWidth.Fill,
                $"Full path of the {noun} program. Leave empty to search the usual install folders and PATH."),
            new FormRow(
                $"Arguments for {noun}",
                $"Placeholders: {placeholders}",
                _argumentsBox,
                EditorWidth.Fill,
                "Arguments of the program. Woodpile replaces each placeholder with a file path. A path with spaces stays one argument. "
                + "The program must keep running until you close its window. For Visual Studio Code add --wait."),
        ];

        SelectInitial(initial.ToolId);
        UpdateEnabledState();
        _updating = false;

        _combo.SelectionChanged += (_, _) =>
        {
            if (_updating)
            {
                return;
            }

            UpdateEnabledState();
            changed();
        };
        _pathBox.TextChanged += (_, _) =>
        {
            if (!_updating)
            {
                changed();
            }
        };
        _argumentsBox.TextChanged += (_, _) =>
        {
            if (_updating)
            {
                return;
            }

            _customArguments = _argumentsBox.Text?.Trim() ?? string.Empty;
            changed();
        };
    }

    public IReadOnlyList<Control> Rows { get; }

    public ExternalToolChoice Choice => new(
        SelectedToolId(),
        _pathBox.Text?.Trim() ?? string.Empty,
        _customArguments);

    private string DefaultCustomArguments => _kind == ExternalToolKind.Diff
        ? ExternalToolCatalog.DefaultCustomDiffArguments
        : ExternalToolCatalog.DefaultCustomMergeArguments;

    private void SelectInitial(string toolId)
    {
        if (string.IsNullOrEmpty(toolId))
        {
            _combo.SelectedIndex = 0;
            return;
        }

        var index = ExternalToolCatalog.Tools.ToList().FindIndex(
            tool => string.Equals(tool.Id, toolId, StringComparison.OrdinalIgnoreCase));
        _combo.SelectedIndex = index >= 0 ? index + 1 : ExternalToolCatalog.Tools.Count + 1;
    }

    private string SelectedToolId()
    {
        var index = _combo.SelectedIndex;
        if (index <= 0)
        {
            return string.Empty;
        }

        return index <= ExternalToolCatalog.Tools.Count
            ? ExternalToolCatalog.Tools[index - 1].Id
            : ExternalToolCatalog.CustomId;
    }

    private void UpdateEnabledState()
    {
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            var id = SelectedToolId();
            var definition = ExternalToolCatalog.Find(id);
            var isCustom = id == ExternalToolCatalog.CustomId;
            _pathBox.IsEnabled = id.Length > 0;
            _browseButton.IsEnabled = id.Length > 0;
            _pathBox.PlaceholderText = isCustom
                ? "Full path of the program"
                : definition is null ? string.Empty : $"Found automatically ({definition.Executable})";
            _argumentsBox.IsEnabled = isCustom;
            _argumentsBox.Text = isCustom
                ? _customArguments
                : definition?.ArgumentsFor(_kind) ?? string.Empty;
        }
        finally
        {
            _updating = wasUpdating;
        }
    }
}
