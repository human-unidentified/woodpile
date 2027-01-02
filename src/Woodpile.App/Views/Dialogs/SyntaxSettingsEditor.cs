using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Woodpile.App.Highlighting;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Platform.Storage;

namespace Woodpile.App.Views;

/// <summary>The rows of Settings for syntax colors.</summary>
internal sealed class SyntaxSettingsEditor
{
    private const string EnabledHint =
        "Colors code in diffs by its language. When it is off, the application reads no file for colors.";
    private const string SizeHint =
        "A larger file has no syntax colors. A very large file takes more time and memory. From 1 to 50 MB.";

    private readonly CheckBox _enabled;
    private readonly NumericUpDown _size;
    private readonly ComboBox _light;
    private readonly ComboBox _dark;

    public SyntaxSettingsEditor(SyntaxPreferences initial, Action changed)
    {
        _light = ThemeBox(isDark: false, initial.LightTheme, "Syntax theme for the light look");
        _dark = ThemeBox(isDark: true, initial.DarkTheme, "Syntax theme for the dark look");
        _enabled = new CheckBox { Content = string.Empty, IsChecked = initial.Enabled };
        AutomationProperties.SetName(_enabled, "Highlight syntax in diffs");
        ToolTip.SetTip(_enabled, EnabledHint);
        _size = new NumericUpDown
        {
            Minimum = Settings.UiSettings.MinSyntaxMaxFileMegabytes,
            Maximum = Settings.UiSettings.MaxSyntaxMaxFileMegabytes,
            Value = initial.MaxFileMegabytes,
            Increment = 1,
            FormatString = "0",
            ParsingNumberStyle = NumberStyles.Integer,
            ClipValueToMinMax = true,
            Width = 120,
        };
        AutomationProperties.SetName(_size, "Highlight files up to (MB)");
        EnableFields();
        _enabled.IsCheckedChanged += (_, _) =>
        {
            EnableFields();
            changed();
        };
        _size.ValueChanged += (_, _) => changed();
        _light.SelectionChanged += (_, _) => changed();
        _dark.SelectionChanged += (_, _) => changed();
        Rows =
        [
            new FormRow(
                "Highlight syntax in diffs",
                "In History, Changes, file history and diff windows.",
                _enabled,
                EditorWidth.Auto,
                EnabledHint),
            new FormRow(
                "Highlight files up to (MB)",
                "A larger file shows without colors.",
                _size,
                EditorWidth.Auto,
                SizeHint),
            new FormRow(
                "Syntax theme, light",
                "Colors of code in diffs in the light theme.",
                _light,
                EditorWidth.Auto,
                "Colors of code in diffs while the application is light. Pale colors are made darker to stay readable."),
            new FormRow(
                "Syntax theme, dark",
                "Colors of code in diffs in the dark theme.",
                _dark,
                EditorWidth.Auto,
                "Colors of code in diffs while the application is dark. Dim colors are made lighter to stay readable."),
        ];
    }

    public Control[] Rows { get; }

    public SyntaxPreferences Value => new(
        _enabled.IsChecked == true,
        (int)(_size.Value ?? Settings.UiSettings.DefaultSyntaxMaxFileMegabytes),
        Selected(_light, isDark: false),
        Selected(_dark, isDark: true));

    private void EnableFields()
    {
        var enabled = _enabled.IsChecked == true;
        _size.IsEnabled = enabled;
        _light.IsEnabled = enabled;
        _dark.IsEnabled = enabled;
    }

    private static ComboBox ThemeBox(bool isDark, string name, string accessibleName)
    {
        var options = SyntaxThemeOptions.For(isDark);
        var box = new ComboBox
        {
            ItemsSource = options.Select(option => option.Label).ToArray(),
            SelectedIndex = IndexOf(options, SyntaxThemeOptions.Normalize(name, isDark)),
            MinWidth = 220,
        };
        AutomationProperties.SetName(box, accessibleName);
        return box;
    }

    private static int IndexOf(IReadOnlyList<SyntaxThemeOption> options, string name)
    {
        for (var index = 0; index < options.Count; index++)
        {
            if (options[index].Name == name)
            {
                return index;
            }
        }

        return 0;
    }

    private static string Selected(ComboBox box, bool isDark) =>
        SyntaxThemeOptions.For(isDark)[Math.Max(0, box.SelectedIndex)].Name;
}
