using Avalonia.Automation;
using Avalonia.Controls;
using Woodpile.App.Highlighting;
using Woodpile.App.ViewModels.Syntax;

namespace Woodpile.App.Views;

/// <summary>The rows of Settings for syntax colors.</summary>
internal sealed class SyntaxSettingsEditor
{
    private readonly ComboBox _light;
    private readonly ComboBox _dark;

    public SyntaxSettingsEditor(SyntaxPreferences initial, Action changed)
    {
        _light = ThemeBox(isDark: false, initial.LightTheme, "Syntax theme for the light look");
        _dark = ThemeBox(isDark: true, initial.DarkTheme, "Syntax theme for the dark look");
        _light.SelectionChanged += (_, _) => changed();
        _dark.SelectionChanged += (_, _) => changed();
        Rows =
        [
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

    public SyntaxPreferences Value => new(Selected(_light, isDark: false), Selected(_dark, isDark: true));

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
